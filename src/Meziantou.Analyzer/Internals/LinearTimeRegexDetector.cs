using System.Globalization;
using System.Text.RegularExpressions;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Detects the regular expressions that the backtracking engine always evaluates in linear time.
/// <para>
/// The detection does not rely on the optimizations of the engine, as they depend on the runtime that executes the regex. It is
/// conservative: a pattern using a syntax that is not supported, or that cannot be proven to be linear, is not linear.
/// </para>
/// <para>
/// A pattern is linear when the number of steps at each start position is bounded by a small constant, except for the
/// unbounded loops over a single character. Such a loop must meet one of the following conditions:
/// </para>
/// <list type="bullet">
/// <item>What follows the loop cannot fail, so the characters are consumed by the match and are never evaluated again.</item>
/// <item>The loop is only evaluated at the beginning of the input, and it cannot match the character that follows it, so there
/// is a single way to exit the loop.</item>
/// </list>
/// </summary>
internal static class LinearTimeRegexDetector
{
    private const double MaxSteps = 500;
    private const int MaxNestingDepth = 50;

    // The other options change the syntax or the direction of the evaluation, or are unknown
    private const RegexOptions SupportedOptions =
        RegexOptions.IgnoreCase |
        RegexOptions.Multiline |
        RegexOptions.ExplicitCapture |
        RegexOptions.Compiled |
        RegexOptions.Singleline |
        RegexOptions.IgnorePatternWhitespace |
        RegexOptions.CultureInvariant;

    public static bool IsLinear(string pattern, RegexOptions options)
    {
        if ((options & ~SupportedOptions) != RegexOptions.None)
            return false;

        var root = new Parser(pattern, options).Parse();
        if (root is null)
            return false;

        var end = new Continuation(RegexCharSet.Empty, CanReachEnd: true, CannotFail: true);
        return Evaluate(root, end, isAnchored: false) is { Steps: <= MaxSteps };
    }

    /// <summary>Computes the cost of a node, or <see langword="null"/> if it cannot be proven to be linear.</summary>
    private static Cost? Evaluate(Node node, Continuation continuation, bool isAnchored)
    {
        return node switch
        {
            CharNode => new Cost(Steps: 1, Paths: 1, isAnchored),
            AssertionNode assertion => new Cost(Steps: 1, Paths: 1, isAnchored || assertion.IsBeginningOfInput),
            SequenceNode sequence => EvaluateSequence(sequence, continuation, isAnchored),
            AlternationNode alternation => EvaluateAlternation(alternation, continuation, isAnchored),
            LoopNode { Body: CharNode } loop => EvaluateCharLoop(loop, continuation, isAnchored),
            LoopNode loop => EvaluateLoop(loop, continuation, isAnchored),
            _ => null,
        };
    }

    private static Cost? EvaluateSequence(SequenceNode node, Continuation continuation, bool isAnchored)
    {
        var continuations = new Continuation[node.Nodes.Count];
        for (var i = node.Nodes.Count - 1; i >= 0; i--)
        {
            continuations[i] = continuation;
            continuation = continuation.Prepend(node.Nodes[i]);
        }

        // Every way to match a node evaluates the rest of the sequence
        var result = new Cost(Steps: 0, Paths: 1, isAnchored);
        for (var i = 0; i < node.Nodes.Count; i++)
        {
            if (Evaluate(node.Nodes[i], continuations[i], result.IsAnchored) is not { } cost)
                return null;

            result = new Cost(result.Steps + (result.Paths * cost.Steps), result.Paths * cost.Paths, cost.IsAnchored);
        }

        return result;
    }

    private static Cost? EvaluateAlternation(AlternationNode node, Continuation continuation, bool isAnchored)
    {
        var result = new Cost(Steps: 0, Paths: 0, IsAnchored: true);
        foreach (var branch in node.Branches)
        {
            if (Evaluate(branch, continuation, isAnchored) is not { } cost)
                return null;

            result = new Cost(result.Steps + cost.Steps, result.Paths + cost.Paths, result.IsAnchored && cost.IsAnchored);
        }

        return result;
    }

    private static Cost? EvaluateCharLoop(LoopNode node, Continuation continuation, bool isAnchored)
    {
        // When the loop exits before the last character it can match, the next character is matched by the loop. So, the
        // continuation fails immediately if it cannot start with a character of the loop.
        var hasSingleExit = continuation.CannotFail || (!continuation.CanReachEnd && continuation.FirstChars.IsDisjointFrom(node.Body.FirstChars));
        if (node.Max is int.MaxValue)
        {
            if (!hasSingleExit || (!isAnchored && !continuation.CannotFail))
                return null;

            return new Cost(node.Min + 1d, Paths: 1, isAnchored);
        }

        // Each iteration matches a character and can evaluate the continuation
        return new Cost(2d * node.Max, hasSingleExit ? 1 : node.Max - node.Min + 1d, isAnchored);
    }

    private static Cost? EvaluateLoop(LoopNode node, Continuation continuation, bool isAnchored)
    {
        if (node.Max > MaxSteps)
            return null;

        var body = node.Body;
        var bodyContinuation = continuation;
        if (node.Max > 1)
        {
            // The body is followed by another iteration or by the continuation of the loop
            bodyContinuation = new Continuation(
                body.FirstChars.Union(continuation.FirstChars),
                continuation.CanReachEnd,
                continuation.CannotFail && (node.Min <= 1 || body.CannotFail));
        }

        if (Evaluate(body, bodyContinuation, isAnchored) is not { } cost)
            return null;

        var steps = 1d;
        var paths = node.Min == 0 ? 1d : 0d;
        var iterationPaths = 1d;
        for (var i = 1; i <= node.Max; i++)
        {
            steps += iterationPaths * cost.Steps;
            iterationPaths *= cost.Paths;
            if (i >= node.Min)
            {
                paths += iterationPaths;
            }

            if (steps > MaxSteps)
                return null;
        }

        return new Cost(steps, paths, node.Min > 0 ? cost.IsAnchored : isAnchored);
    }

    /// <param name="Steps">The maximum number of steps to evaluate all the ways to match the node, except for the unbounded loops.</param>
    /// <param name="Paths">The maximum number of ways to match the node from a position that evaluate what follows the node.</param>
    /// <param name="IsAnchored">Indicates whether what follows the node is only evaluated for a match that starts at the beginning of the input.</param>
    private readonly record struct Cost(double Steps, double Paths, bool IsAnchored);

    /// <summary>Describes what is evaluated after a node, up to the end of the pattern.</summary>
    /// <param name="FirstChars">The characters that can follow the node.</param>
    /// <param name="CanReachEnd">Indicates whether the end of the pattern can be reached without matching a character.</param>
    /// <param name="CannotFail">Indicates whether the match always succeeds once the node is matched.</param>
    private readonly record struct Continuation(RegexCharSet FirstChars, bool CanReachEnd, bool CannotFail)
    {
        public Continuation Prepend(Node node)
        {
            return new Continuation(
                node.CanBeEmpty ? node.FirstChars.Union(FirstChars) : node.FirstChars,
                node.CanBeEmpty && CanReachEnd,
                node.CannotFail && CannotFail);
        }
    }

    /// <param name="FirstChars">The characters that can follow the position where the node is evaluated when it matches.</param>
    /// <param name="CanBeEmpty">Indicates whether the node can match without restricting the next character to <paramref name="FirstChars"/>.</param>
    /// <param name="CannotFail">Indicates whether the node matches at any position.</param>
    private abstract record Node(RegexCharSet FirstChars, bool CanBeEmpty, bool CannotFail);

    private sealed record CharNode(RegexCharSet Chars) : Node(Chars, CanBeEmpty: false, CannotFail: false);

    private sealed record AssertionNode(RegexCharSet FirstChars, bool CanBeEmpty, bool IsBeginningOfInput) : Node(FirstChars, CanBeEmpty, CannotFail: false)
    {
        public static AssertionNode BeginningOfInput { get; } = new(RegexCharSet.Empty, CanBeEmpty: true, IsBeginningOfInput: true);

        public static AssertionNode Other { get; } = new(RegexCharSet.Empty, CanBeEmpty: true, IsBeginningOfInput: false);

        // It can also match before the last character, if it is a new line. This is not a character that can follow a loop, as this
        // adds a single way to exit the loop, and there is at most one character to evaluate after it.
        public static AssertionNode EndOfInput { get; } = new(RegexCharSet.Empty, CanBeEmpty: false, IsBeginningOfInput: false);

        public static AssertionNode EndOfLine { get; } = new(RegexCharSet.NewLine, CanBeEmpty: false, IsBeginningOfInput: false);
    }

    private sealed record SequenceNode(List<Node> Nodes) : Node(GetFirstChars(Nodes), Nodes.TrueForAll(node => node.CanBeEmpty), Nodes.TrueForAll(node => node.CannotFail))
    {
        private static RegexCharSet GetFirstChars(List<Node> nodes)
        {
            var result = RegexCharSet.Empty;
            foreach (var node in nodes)
            {
                result = result.Union(node.FirstChars);
                if (!node.CanBeEmpty)
                    break;
            }

            return result;
        }
    }

    private sealed record AlternationNode(List<Node> Branches) : Node(GetFirstChars(Branches), Branches.Exists(node => node.CanBeEmpty), Branches.Exists(node => node.CannotFail))
    {
        private static RegexCharSet GetFirstChars(List<Node> branches)
        {
            var result = RegexCharSet.Empty;
            foreach (var branch in branches)
            {
                result = result.Union(branch.FirstChars);
            }

            return result;
        }
    }

    private sealed record LoopNode(Node Body, int Min, int Max) : Node(Body.FirstChars, Min == 0 || Body.CanBeEmpty, Min == 0 || Body.CannotFail);

    /// <summary>
    /// Parses the subset of the syntax that can be evaluated in linear time. The methods return <see langword="null"/> when the
    /// pattern is invalid or not supported (lookarounds, backreferences, conditional expressions, balancing groups, etc.).
    /// </summary>
    private sealed class Parser(string pattern, RegexOptions options)
    {
        private RegexOptions _options = options;
        private int _position;
        private int _depth;

        private bool IsAtEnd => _position >= pattern.Length;

        public Node? Parse()
        {
            var node = ParseAlternation();
            return IsAtEnd ? node : null;
        }

        private bool HasOption(RegexOptions option) => (_options & option) != RegexOptions.None;

        private bool StartsWith(string value) => string.CompareOrdinal(pattern, _position, value, 0, value.Length) == 0;

        private bool TryRead(char c)
        {
            if (IsAtEnd || pattern[_position] != c)
                return false;

            _position++;
            return true;
        }

        private Node? ParseAlternation()
        {
            var branches = new List<Node>();
            do
            {
                if (ParseSequence() is not { } branch)
                    return null;

                branches.Add(branch);
            }
            while (TryRead('|'));

            return branches is [var singleBranch] ? singleBranch : new AlternationNode(branches);
        }

        private Node? ParseSequence()
        {
            var nodes = new List<Node>();
            while (true)
            {
                if (!SkipBlanks())
                    return null;

                if (IsAtEnd || pattern[_position] is '|' or ')')
                    return nodes is [var singleNode] ? singleNode : new SequenceNode(nodes);

                if (TryParseInlineOptions())
                    continue;

                if (ParseAtom() is not { } node || !SkipBlanks())
                    return null;

                if (TryParseQuantifier(out var min, out var max))
                {
                    if (min > max || !SkipBlanks())
                        return null;

                    // The laziness changes the order in which the paths are evaluated, not their number
                    TryRead('?');
                    node = new LoopNode(node, min, max);
                }

                nodes.Add(node);
            }
        }

        /// <summary>Skips the comments and the ignored whitespaces. Returns <see langword="false"/> if a comment is not closed.</summary>
        private bool SkipBlanks()
        {
            while (!IsAtEnd)
            {
                if (HasOption(RegexOptions.IgnorePatternWhitespace) && pattern[_position] is (' ' or '\t' or '\n' or '\f' or '\r'))
                {
                    _position++;
                }
                else if (HasOption(RegexOptions.IgnorePatternWhitespace) && pattern[_position] is '#')
                {
                    var end = pattern.IndexOf("\n", _position, StringComparison.Ordinal);
                    _position = end < 0 ? pattern.Length : end;
                }
                else if (StartsWith("(?#"))
                {
                    var end = pattern.IndexOf(")", _position, StringComparison.Ordinal);
                    if (end < 0)
                        return false;

                    _position = end + 1;
                }
                else
                {
                    return true;
                }
            }

            return true;
        }

        /// <summary>Parses <c>(?i-s)</c>, which applies until the end of the current group.</summary>
        private bool TryParseInlineOptions()
        {
            var start = _position;
            if (StartsWith("(?"))
            {
                _position += 2;
                var newOptions = ReadOptions();
                if (_position > start + 2 && TryRead(')'))
                {
                    _options = newOptions;
                    return true;
                }
            }

            _position = start;
            return false;
        }

        private RegexOptions ReadOptions()
        {
            var result = _options;
            var remove = false;
            for (; !IsAtEnd; _position++)
            {
                if (pattern[_position] is '-' or '+')
                {
                    remove = pattern[_position] is '-';
                    continue;
                }

                var option = pattern[_position] switch
                {
                    'i' or 'I' => RegexOptions.IgnoreCase,
                    'm' or 'M' => RegexOptions.Multiline,
                    'n' or 'N' => RegexOptions.ExplicitCapture,
                    's' or 'S' => RegexOptions.Singleline,
                    'x' or 'X' => RegexOptions.IgnorePatternWhitespace,
                    _ => RegexOptions.None,
                };

                if (option is RegexOptions.None)
                    break;

                result = remove ? result & ~option : result | option;
            }

            return result;
        }

        private bool TryParseQuantifier(out int min, out int max)
        {
            (min, max) = (0, int.MaxValue);
            if (TryRead('*'))
                return true;

            if (TryRead('+'))
            {
                min = 1;
                return true;
            }

            if (TryRead('?'))
            {
                max = 1;
                return true;
            }

            // The brace is a literal when it is not the start of a valid quantifier
            var start = _position;
            if (TryRead('{') && TryReadNumber(out min))
            {
                max = min;
                if (TryRead(',') && !TryReadNumber(out max))
                {
                    max = int.MaxValue;
                }

                if (TryRead('}'))
                    return true;
            }

            _position = start;
            return false;
        }

        private bool TryReadNumber(out int value)
        {
            var start = _position;
            while (!IsAtEnd && pattern[_position] is >= '0' and <= '9')
            {
                _position++;
            }

            // A number that is too big is invalid. The brace is then considered as a literal, but its value does not matter
            // as the regex cannot be created.
            return int.TryParse(pattern[start.._position], NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private Node? ParseAtom()
        {
            var c = pattern[_position++];
            switch (c)
            {
                case '(':
                    return ParseGroup();

                case '[':
                    return ParseCharClass() is { } charClass ? new CharNode(charClass) : null;

                case '\\':
                    return ParseEscape();

                case '^':
                    return HasOption(RegexOptions.Multiline) ? AssertionNode.Other : AssertionNode.BeginningOfInput;

                case '$':
                    return HasOption(RegexOptions.Multiline) ? AssertionNode.EndOfLine : AssertionNode.EndOfInput;

                case '.':
                    return new CharNode(HasOption(RegexOptions.Singleline) ? RegexCharSet.All : RegexCharSet.NewLine.Negate());

                case '*' or '+' or '?':
                    return null;

                default:
                    return CreateLiteral(c);
            }
        }

        private CharNode CreateLiteral(char c) => new(RegexCharSet.FromRange(c, c, HasOption(RegexOptions.IgnoreCase)));

        private Node? ParseGroup()
        {
            if (_depth >= MaxNestingDepth)
                return null;

            var outerOptions = _options;
            if (TryRead('?') && !TryParseGroupKind())
                return null;

            _depth++;
            var node = ParseAlternation();
            _depth--;
            _options = outerOptions;
            return TryRead(')') ? node : null;
        }

        private bool TryParseGroupKind()
        {
            // An atomic group only removes some paths
            if (TryRead('>'))
                return true;

            if (TryRead('<'))
                return TryReadGroupName('>');

            if (TryRead('\''))
                return TryReadGroupName('\'');

            _options = ReadOptions();
            return TryRead(':');
        }

        private bool TryReadGroupName(char terminator)
        {
            var start = _position;
            while (!IsAtEnd && (char.IsLetterOrDigit(pattern[_position]) || pattern[_position] is '_'))
            {
                _position++;
            }

            return _position > start && TryRead(terminator);
        }

        private Node? ParseEscape()
        {
            if (IsAtEnd)
                return null;

            switch (pattern[_position])
            {
                case 'A':
                    _position++;
                    return AssertionNode.BeginningOfInput;

                case 'b' or 'B' or 'G':
                    _position++;
                    return AssertionNode.Other;

                case 'Z' or 'z':
                    _position++;
                    return AssertionNode.EndOfInput;
            }

            if (TryParseCharClassEscape(out var chars))
                return new CharNode(chars);

            return TryParseCharEscape(out var c) ? CreateLiteral(c) : null;
        }

        /// <summary>Parses the escapes that match a set of characters. The position is after the backslash.</summary>
        private bool TryParseCharClassEscape(out RegexCharSet result)
        {
            result = RegexCharSet.Empty;
            if (IsAtEnd)
                return false;

            var c = pattern[_position];
            switch (c)
            {
                case 'd' or 'D':
                    result = RegexCharSet.Digit;
                    break;

                case 'w' or 'W':
                    result = RegexCharSet.Word;
                    break;

                case 's' or 'S':
                    result = RegexCharSet.WhiteSpace;
                    break;

                case 'p' or 'P':
                    var end = pattern.IndexOf("}", _position, StringComparison.Ordinal);
                    if (end < 0 || pattern[_position + 1] is not '{')
                        return false;

                    result = RegexCharSet.FromUnicodeName(pattern[(_position + 2)..end], HasOption(RegexOptions.IgnoreCase));
                    _position = end;
                    break;

                default:
                    return false;
            }

            _position++;
            if (c is 'D' or 'W' or 'S' or 'P')
            {
                result = result.Negate();
            }

            return true;
        }

        /// <summary>Parses the escapes that match a single character. The position is after the backslash.</summary>
        private bool TryParseCharEscape(out char result)
        {
            result = '\0';
            if (IsAtEnd)
                return false;

            var c = pattern[_position++];
            switch (c)
            {
                case 'x':
                    return TryReadHexadecimal(length: 2, out result);

                case 'u':
                    return TryReadHexadecimal(length: 4, out result);
            }

            result = c switch
            {
                'a' => '\a',
                'e' => '\u001B',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'v' => '\v',
                _ => c,
            };

            // The other letters and digits are backreferences, octal numbers, control characters, or invalid escapes
            return result != c || !(char.IsLetterOrDigit(c) || c is '_');
        }

        private bool TryReadHexadecimal(int length, out char result)
        {
            result = '\0';
            if (_position + length > pattern.Length)
                return false;

            var text = pattern.Substring(_position, length);
            _position += length;
            if (!ushort.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
                return false;

            result = (char)value;
            return true;
        }

        /// <summary>Parses a character class. The position is after the opening bracket.</summary>
        private RegexCharSet? ParseCharClass()
        {
            var result = RegexCharSet.Empty;
            var isNegated = TryRead('^');
            for (var isFirst = true; !IsAtEnd; isFirst = false)
            {
                if (!isFirst && TryRead(']'))
                    return isNegated ? result.Negate() : result;

                // Subtraction: [a-z-[aeiou]]
                if (!isFirst && StartsWith("-["))
                {
                    _position += 2;
                    if (_depth >= MaxNestingDepth)
                        return null;

                    _depth++;
                    var subtraction = ParseCharClass();
                    _depth--;
                    if (subtraction is null || !TryRead(']'))
                        return null;

                    return (isNegated ? result.Negate() : result).Except(subtraction.Value);
                }

                if (pattern[_position] is '\\')
                {
                    _position++;
                    if (TryParseCharClassEscape(out var chars))
                    {
                        result = result.Union(chars);
                        continue;
                    }

                    _position--;
                }

                if (!TryReadCharClassCharacter(out var first))
                    return null;

                var last = first;

                // The hyphen is a literal at the end of the class, and starts a subtraction before a bracket: [a-] and [a-[b]]
                if (_position + 1 < pattern.Length && pattern[_position] is '-' && pattern[_position + 1] is not (']' or '['))
                {
                    _position++;
                    if (!TryReadCharClassCharacter(out last) || last < first)
                        return null;
                }

                result = result.Union(RegexCharSet.FromRange(first, last, HasOption(RegexOptions.IgnoreCase)));
            }

            return null;
        }

        private bool TryReadCharClassCharacter(out char result)
        {
            result = '\0';
            if (IsAtEnd)
                return false;

            // [:name:] is reserved
            if (StartsWith("[:"))
                return false;

            result = pattern[_position++];
            if (result is not '\\')
                return true;

            if (TryRead('b'))
            {
                result = '\b';
                return true;
            }

            return TryParseCharEscape(out result);
        }
    }
}

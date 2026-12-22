using System.Globalization;
using System.Runtime.InteropServices;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// An approximation of the characters matched by a single-character construct of a regular expression.
/// <para>
/// The exact set depends on the runtime and on the culture (Unicode version, case equivalences), so it is described by the
/// characters it may contain and by the characters it always contains. The latter are only needed to negate the set. The ASCII
/// characters are tracked individually, and the other characters by Unicode category.
/// </para>
/// </summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct RegexCharSet
{
    private static readonly string[] CategoryNames =
    [
        "Lu", "Ll", "Lt", "Lm", "Lo", "Mn", "Mc", "Me", "Nd", "Nl", "No", "Zs", "Zl", "Zp", "Cc",
        "Cf", "Cs", "Co", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po", "Sm", "Sc", "Sk", "So", "Cn",
    ];

    // \s contains U+0085, but not the other control characters, so this character is tracked individually
    private const char NextLine = '\u0085';
    private const uint NextLineMask = 1u << 30;
    private const uint AllNonAscii = (1u << 31) - 1;

    // The categories containing characters that have a case equivalence, such as U+2160 (Nl), U+24B6 (So), or U+0345 (Mn)
    private static readonly uint CasedCategories =
        GetMask(UnicodeCategory.UppercaseLetter) |
        GetMask(UnicodeCategory.LowercaseLetter) |
        GetMask(UnicodeCategory.TitlecaseLetter) |
        GetMask(UnicodeCategory.NonSpacingMark) |
        GetMask(UnicodeCategory.LetterNumber) |
        GetMask(UnicodeCategory.OtherSymbol);

    private readonly Mask _possible;
    private readonly Mask _certain;

    private RegexCharSet(Mask possible, Mask certain)
    {
        _possible = possible;
        _certain = certain;
    }

    public static RegexCharSet Empty => default;

    public static RegexCharSet All { get; } = new(Mask.All, Mask.All);

    public static RegexCharSet Unknown { get; } = new(Mask.All, default);

    public static RegexCharSet NewLine { get; } = FromRange('\n', '\n', ignoreCase: false);

    public static RegexCharSet Digit { get; } = FromCategories(GetMask(UnicodeCategory.DecimalDigitNumber));

    public static RegexCharSet Word { get; } = CreateWord();

    public static RegexCharSet WhiteSpace { get; } = CreateWhiteSpace();

    public static RegexCharSet FromRange(char first, char last, bool ignoreCase)
    {
        var possible = default(Mask);
        for (int c = first; c <= last && c < 128; c++)
        {
            possible |= Mask.FromAscii((char)c);
        }

        // A category is never entirely covered by a range
        var certain = possible;

        if (last >= 128)
        {
            var start = Math.Max((int)first, 128);
            if (last - start > 1024)
            {
                possible |= new Mask(0, 0, AllNonAscii);
            }
            else
            {
                for (var c = start; c <= last; c++)
                {
                    possible |= new Mask(0, 0, GetNonAsciiMask((char)c));
                }
            }
        }

        return ignoreCase ? AddCaseEquivalences(possible, certain) : new(possible, certain);
    }

    /// <summary>Gets the set of a Unicode category (<c>Lu</c>) or of a group of categories (<c>L</c>).</summary>
    public static RegexCharSet FromUnicodeName(string name, bool ignoreCase)
    {
        // The way the case is ignored for the categories depends on the runtime
        if (ignoreCase || name.Length is 0 or > 2)
            return Unknown;

        var categories = 0u;
        for (var i = 0; i < CategoryNames.Length; i++)
        {
            if (CategoryNames[i].StartsWith(name, StringComparison.Ordinal))
            {
                categories |= 1u << i;
            }
        }

        return categories == 0 ? Unknown : FromCategories(categories);
    }

    public RegexCharSet Union(RegexCharSet other) => new(_possible | other._possible, _certain | other._certain);

    public RegexCharSet Except(RegexCharSet other) => new(_possible & ~other._certain, _certain & ~other._possible);

    public RegexCharSet Negate() => All.Except(this);

    /// <summary>Indicates whether no character can be in both sets. Returns <see langword="false"/> when it is uncertain.</summary>
    public bool IsDisjointFrom(RegexCharSet other) => (_possible & other._possible) == default;

    public bool MayContain(char c) => (_possible & Mask.FromChar(c)) != default;

    public bool AlwaysContains(char c)
    {
        var mask = Mask.FromChar(c);
        return (_certain & mask) == mask;
    }

    private static uint GetMask(UnicodeCategory category) => 1u << (int)category;

    private static uint GetNonAsciiMask(char c)
    {
        if (c is NextLine)
            return NextLineMask;

        // The character may be assigned to any category in another version of Unicode
        var category = CharUnicodeInfo.GetUnicodeCategory(c);
        return category is UnicodeCategory.OtherNotAssigned ? AllNonAscii : GetMask(category);
    }

    private static RegexCharSet FromCategories(uint categories)
    {
        var mask = new Mask(0, 0, categories);
        if ((categories & GetMask(UnicodeCategory.Control)) != 0)
        {
            mask |= new Mask(0, 0, NextLineMask);
        }

        for (var c = '\0'; c < 128; c++)
        {
            if ((categories & GetMask(CharUnicodeInfo.GetUnicodeCategory(c))) != 0)
            {
                mask |= Mask.FromAscii(c);
            }
        }

        return new(mask, mask);
    }

    private static RegexCharSet CreateWord()
    {
        return FromCategories(
            GetMask(UnicodeCategory.UppercaseLetter) |
            GetMask(UnicodeCategory.LowercaseLetter) |
            GetMask(UnicodeCategory.TitlecaseLetter) |
            GetMask(UnicodeCategory.ModifierLetter) |
            GetMask(UnicodeCategory.OtherLetter) |
            GetMask(UnicodeCategory.NonSpacingMark) |
            GetMask(UnicodeCategory.DecimalDigitNumber) |
            GetMask(UnicodeCategory.ConnectorPunctuation));
    }

    private static RegexCharSet CreateWhiteSpace()
    {
        var mask = new Mask(0, 0, NextLineMask | GetMask(UnicodeCategory.SpaceSeparator) | GetMask(UnicodeCategory.LineSeparator) | GetMask(UnicodeCategory.ParagraphSeparator));
        foreach (var c in " \t\n\v\f\r")
        {
            mask |= Mask.FromAscii(c);
        }

        return new(mask, mask);
    }

    private static RegexCharSet AddCaseEquivalences(Mask possible, Mask certain)
    {
        var hasNonAsciiCasedCharacter = (possible.NonAscii & CasedCategories) != 0;
        var hasAsciiLetter = false;
        for (var lower = 'a'; lower <= 'z'; lower++)
        {
            var upper = (char)(lower - 'a' + 'A');
            var both = Mask.FromAscii(lower) | Mask.FromAscii(upper);
            if ((possible & both) != default)
            {
                hasAsciiLetter = true;
                possible |= both;
            }

            // 'i' and 'I' are not equivalent in all the cultures
            if (lower is not 'i' && (certain & both) != default)
            {
                certain |= both;
            }
        }

        // Some non-ASCII characters are equivalent to an ASCII letter: U+0130 and U+0131 (i), U+017F (s), U+212A (k)
        if (hasNonAsciiCasedCharacter)
        {
            foreach (var c in "iIkKsS")
            {
                possible |= Mask.FromAscii(c);
            }
        }

        if (hasAsciiLetter || hasNonAsciiCasedCharacter)
        {
            possible |= new Mask(0, 0, CasedCategories);
        }

        return new(possible, certain);
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Mask(ulong Low, ulong High, uint NonAscii)
    {
        public static Mask All => new(ulong.MaxValue, ulong.MaxValue, AllNonAscii);

        public static Mask FromAscii(char c) => c < 64 ? new(1ul << c, 0, 0) : new(0, 1ul << (c - 64), 0);

        public static Mask FromChar(char c) => c < 128 ? FromAscii(c) : new(0, 0, GetNonAsciiMask(c));

        public static Mask operator |(Mask left, Mask right) => new(left.Low | right.Low, left.High | right.High, left.NonAscii | right.NonAscii);

        public static Mask operator &(Mask left, Mask right) => new(left.Low & right.Low, left.High & right.High, left.NonAscii & right.NonAscii);

        public static Mask operator ~(Mask value) => new(~value.Low, ~value.High, ~value.NonAscii & AllNonAscii);
    }
}

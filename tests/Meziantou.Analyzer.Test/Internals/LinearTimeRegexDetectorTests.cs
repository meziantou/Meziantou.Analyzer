using System.Globalization;
using System.Text.RegularExpressions;
using Meziantou.Analyzer.Internals;

namespace Meziantou.Analyzer.Test.Internals;

public sealed class LinearTimeRegexDetectorTests
{
    [Theory]
    // No unbounded loop
    [InlineData("")]
    [InlineData("foo|bar")]
    [InlineData(@"\d{4}-\d{2}-\d{2}")]
    [InlineData(@"^\d{1,3}(?:\.\d{1,3}){3}$")]
    [InlineData(@"\bfoo\b")]
    [InlineData("a{2")]
    [InlineData("a{,3}")]
    // The match succeeds after the unbounded loop
    [InlineData(@"\s+")]
    [InlineData(@"foo\d*")]
    [InlineData("a+|b+")]
    [InlineData("a+b*c?")]
    [InlineData("x(?:[a-z]+)?")]
    [InlineData(@"(?<name>\w+?)")]
    // Anchored, and there is a single way to exit the loops
    [InlineData("^[a-z]+$")]
    [InlineData(@"\A[a-z]+\z")]
    [InlineData("^[a-z]+-[a-z]+$")]
    [InlineData("^(?:a+b|c+d)$")]
    [InlineData("(^a+)b")]
    [InlineData(@"^\S+\s+\S+$")]
    [InlineData(@"^\w+\W")]
    [InlineData("^[^,]+,[^,]+$")]
    [InlineData("^[^\u00E9,]+,")]
    [InlineData(@"^\s+$")]
    [InlineData(@"^\s+\Z")]
    [InlineData(@"^[\w-[\d]]+\d")]
    [InlineData("^[a-]+b")]
    [InlineData("^[]a]+b")]
    [InlineData(@"^(?>\d+)\p{L}")]
    [InlineData("^a+(?#comment)b")]
    [InlineData("^a{2,}b")]
    [InlineData("a{2,}")]
    [InlineData(@"^a+\x41")]
    [InlineData("^(?'name'a+)b")]
    [InlineData("^(?:b|a+)A")]
    public void Linear(string pattern)
    {
        Assert.True(LinearTimeRegexDetector.IsLinear(pattern, RegexOptions.None));
        _ = new Regex(pattern, RegexOptions.None, Regex.InfiniteMatchTimeout);
    }

    [Theory]
    // Not anchored
    [InlineData("[a-z]+$")]
    [InlineData(@"\s+$")]
    [InlineData(@"[a-z]+\d")]
    [InlineData(@"[a-z]+\b")]
    [InlineData(@"(?>x?[a-z]+)\d")]
    [InlineData("(?:a+b)?")]
    [InlineData("(?:a+b|)")]
    [InlineData("^?a+b")]
    [InlineData(@"\Ga+b")]
    [InlineData("a{2,}b")]
    [InlineData("(?:^|x)a+b")]
    // The loop can match the following character
    [InlineData("^.*,.*;")]
    [InlineData("^a+a")]
    [InlineData("^a+b?a")]
    [InlineData(@"^a+\b")]
    [InlineData(@"^\w+\d")]
    [InlineData("^[a-z]+(?i)K")]
    [InlineData("^a{2,}a")]
    [InlineData(@"^A+\x41")]
    [InlineData("^(?'name'a+)a")]
    [InlineData("^(?:(?i)b|a+)A")]
    // Nested loops
    [InlineData("^([a-z]+)*$")]
    [InlineData("^(a|a)*$")]
    // Too many paths
    [InlineData("(a|a){1,30}b")]
    [InlineData("(a?){25}a{25}")]
    [InlineData("a{1000}b")]
    [InlineData("a{1,2147483647}b")]
    // Not supported
    [InlineData(@"(a)\1")]
    [InlineData("(?=a)b")]
    [InlineData("(?<!a)b")]
    [InlineData("(?(a)b|c)")]
    [InlineData("(?<a>a)(?<b-a>b)")]
    [InlineData("[[:a:]]")]
    // Invalid
    [InlineData("(")]
    [InlineData(")")]
    [InlineData("[a")]
    [InlineData("[z-a]")]
    [InlineData("*")]
    [InlineData("a**")]
    [InlineData("a{3,1}")]
    [InlineData("\\")]
    [InlineData(@"\p")]
    [InlineData(@"\u12")]
    [InlineData("(?")]
    [InlineData("(?<")]
    [InlineData("(?#")]
    public void NotLinear(string pattern)
    {
        Assert.False(LinearTimeRegexDetector.IsLinear(pattern, RegexOptions.None));
    }

    [Theory]
    [InlineData("^a+b", RegexOptions.Multiline, false)]
    [InlineData(@"\Aa+b", RegexOptions.Multiline, true)]
    [InlineData(@"\A\s+$", RegexOptions.None, true)]
    [InlineData(@"\A\s+$", RegexOptions.Multiline, false)]
    [InlineData(@"\A.+$", RegexOptions.Multiline, true)]
    [InlineData("^.+\n", RegexOptions.None, true)]
    [InlineData("^.+\n", RegexOptions.Singleline, false)]
    [InlineData("^a+A", RegexOptions.None, true)]
    [InlineData("^a+A", RegexOptions.IgnoreCase, false)]
    [InlineData("^i+\u0130", RegexOptions.IgnoreCase, false)]
    [InlineData("^k+\u212A", RegexOptions.IgnoreCase, false)]
    [InlineData("^(?i:a+)A", RegexOptions.None, false)]
    [InlineData("^(?i:b)a+A", RegexOptions.None, true)]
    [InlineData("^(?-i)a+A", RegexOptions.IgnoreCase, true)]
    [InlineData("^a+ a", RegexOptions.None, true)]
    [InlineData("^a+ a", RegexOptions.IgnorePatternWhitespace, false)]
    [InlineData("^a + b # a", RegexOptions.IgnorePatternWhitespace, true)]
    [InlineData("a", RegexOptions.RightToLeft, false)]
    [InlineData("a", RegexOptions.ECMAScript, false)]
    [InlineData("a", (RegexOptions)(1 << 20), false)]
    [InlineData("a", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, true)]
    public void Options(string pattern, RegexOptions options, bool expected)
    {
        Assert.Equal(expected, LinearTimeRegexDetector.IsLinear(pattern, options));
    }

    // Each character is a step, and the limit is 500 steps
    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void MaxSteps(int length, bool expected)
    {
        Assert.Equal(expected, LinearTimeRegexDetector.IsLinear(new string('a', length), RegexOptions.None));
    }

    [Fact]
    public void DeeplyNestedGroups()
    {
        Assert.False(LinearTimeRegexDetector.IsLinear(new string('(', 100_000), RegexOptions.None));
    }

    [Fact]
    public void CharSet_Shorthands()
    {
        (string Pattern, RegexCharSet Set)[] sets =
        [
            (@"\d", RegexCharSet.Digit),
            (@"\D", RegexCharSet.Digit.Negate()),
            (@"\w", RegexCharSet.Word),
            (@"\W", RegexCharSet.Word.Negate()),
            (@"\s", RegexCharSet.WhiteSpace),
            (@"\S", RegexCharSet.WhiteSpace.Negate()),
            (@"\p{L}", RegexCharSet.FromUnicodeName("L", ignoreCase: false)),
            (@"[^\u00E9-\u0170]", RegexCharSet.FromRange('\u00E9', '\u0170', ignoreCase: false).Negate()),
        ];

        foreach (var (pattern, set) in sets)
        {
            var regex = new Regex(pattern, RegexOptions.None, Regex.InfiniteMatchTimeout);
            for (var i = 0; i <= char.MaxValue; i++)
            {
                var c = (char)i;
                var isMatch = regex.IsMatch(c.ToString());
                Assert.True(isMatch ? set.MayContain(c) : !set.AlwaysContains(c), $"{pattern} U+{i:X4}");
            }
        }
    }

    // The detector must consider that a loop overlaps all the characters the class can match, whatever the culture. The
    // verdict of "^[class]+(?-i:c)" is compared to the characters matched by the regex engine.
    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("tr-TR")]
    public void CharClass_NeverMissesAnOverlap(string cultureName)
    {
        string[] classes =
        [
            ".", @"\d", @"\D", @"\w", @"\W", @"\s", @"\S", @"\p{L}", @"\p{Lu}", @"\P{Lu}", @"\P{N}", @"\p{IsGreek}",
            "i", "I", "k", "s", "\u00E9", "\u0130", "\u0131", "\u017F", "\u212A", "\u2160", "\u0345",
            "[a-z]", "[A-Z]", "[A-f]", "[^i]", "[^I]", "[^k]", "[^a-z]", "[^\u0130]", "[^\u212A]", @"[^\w]", @"[^\S]", @"[^\P{L}]",
            "[\u00E9-\u0170]", "[^\u00E9-\u0170]", "[\u0080-\uFFFF]", "[^\u0080-\uFFFF]",
            "[a-z-[aeiou]]", "[a-z-[^i]]", "[^a-z-[I]]", @"[\w-[\d]]", @"[\w-[k-[K]]]", "[a-[b]]",
            "[]a]", "[a-]", "[-a]", "[+--]", @"[\b\]\-]", @"[\x41\u0061]", @"[\w-.]",
        ];

        // All the ASCII characters, and the other characters that have a specific behavior or that represent a category
        var characters = Enumerable.Range(0, 128).Select(value => (char)value)
            .Concat("\u0085\u00A0\u00AA\u00B5\u00C9\u00E9\u0130\u0131\u0170\u0171\u017F\u01C5\u02B0\u0345\u0378\u0391\u03B1\u0660\u0903\u200B\u200D\u2028\u2029\u203F\u2160\u2170\u212A\u24B6\u24D0\u4E00\uD800\uE000\uFFFF")
            .ToArray();

        var culture = CultureInfo.GetCultureInfo(cultureName);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            foreach (var charClass in classes)
            {
                foreach (var options in new[] { RegexOptions.None, RegexOptions.IgnoreCase, RegexOptions.Singleline })
                {
                    var regex = new Regex(charClass, options, Regex.InfiniteMatchTimeout);
                    Assert.True(LinearTimeRegexDetector.IsLinear(charClass, options), $"{charClass} is not supported");

                    foreach (var c in characters)
                    {
                        if (regex.IsMatch(c.ToString()))
                        {
                            // The case of the last character is not ignored, as its equivalences would hide the ones missing from the class
                            var pattern = $@"^{charClass}+(?-i:\u{(int)c:X4})";
                            Assert.False(LinearTimeRegexDetector.IsLinear(pattern, options), $"{pattern} ({options})");
                        }
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}

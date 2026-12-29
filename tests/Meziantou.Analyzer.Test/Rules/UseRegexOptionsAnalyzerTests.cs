using Microsoft.CodeAnalysis.Testing;
using CodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.RegexMethodUsageAnalyzer,
    Meziantou.Analyzer.Rules.UseRegexExplicitCaptureOptionsFixer>;
using UnsafeCodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.RegexMethodUsageAnalyzer,
    Meziantou.Analyzer.Rules.UseRegexExplicitCaptureOptionsUnsafeFixer>;
using GeneratedRegexCodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.GeneratedRegexAttributeUsageAnalyzer,
    Meziantou.Analyzer.Rules.UseRegexExplicitCaptureOptionsFixer>;
using UnsafeGeneratedRegexCodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.GeneratedRegexAttributeUsageAnalyzer,
    Meziantou.Analyzer.Rules.UseRegexExplicitCaptureOptionsUnsafeFixer>;

namespace Meziantou.Analyzer.Test.Rules;

public sealed class UseRegexOptionsAnalyzerTests
{
    // The Regex source generator does not run, so the partial members the tests declare are given a dummy
    // implementation part, which the generator would otherwise provide.
    private static CodeFixTest CreateTest()
    {
        var test = new CodeFixTest();
        test.AdditionalAnalyzers.Add(new Meziantou.Analyzer.Rules.GeneratedRegexAttributeUsageAnalyzer());

        // Both analyzers derive from RegexUsageAnalyzerBase, so they report the same descriptors
        test.MarkupOptions = MarkupOptions.UseFirstDescriptor;
        return test;
    }

    private static string MarkOptions(string options, bool isValid) => isValid ? options : "{|MA0023:" + options + "|}";

    [Theory]
    [InlineData("([a-z]+)", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase", false)]
    [InlineData("([a-z]+)", "RegexOptions.None", false)]
    [InlineData("([a-z]+)", "RegexOptions.ExplicitCapture", true)]
    [InlineData("(?<test>[a-z]+)", "RegexOptions.None", true)]
    // The pattern contains a '(' but no group to name
    [InlineData("(?:[a-z]+)", "RegexOptions.None", true)]
    [InlineData("(?=[a-z]+)", "RegexOptions.None", true)]
    public Task IsMatch_RegexOptions(string regex, string options, bool isValid)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                void Test()
                {
                    Regex.IsMatch("test", "{{regex}}", {{MarkOptions(options, isValid)}}, default);
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task IsMatch_RegexOptions_CodeFix()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Text.RegularExpressions;
            class TestClass
            {
                void Test()
                {
                    Regex.IsMatch("test", "([a-z]+)", {|MA0023:RegexOptions.None|}, default);
                }
            }
            """;
        test.FixedCode = """
            using System.Text.RegularExpressions;
            class TestClass
            {
                void Test()
                {
                    Regex.IsMatch("test", "([a-z]+)", RegexOptions.None | RegexOptions.ExplicitCapture, default);
                }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("""Regex.IsMatch("", "(a)", $$)""")]
    [InlineData("""Regex.IsMatch("", @"(?<n>a)(b)(?=c-d)(?<=e-f)(?<!g-h)\d", $$)""")]
    [InlineData("""Regex.Replace("", "(a)", "b", $$)""")]
    [InlineData("""Regex.Match("", "(a)", $$).Success""")]
    [InlineData("""Regex.Match("", "(a)", $$).Value""")]
    [InlineData("""Regex.Match("", "(a)", $$).Index""")]
    [InlineData("""Regex.Match("", "(a)", $$).Length""")]
    [InlineData("""Regex.Match("", "(a)", $$).ToString()""")]
    [InlineData("""Regex.Matches("", "(a)", $$).Count""")]
    [InlineData("""new Regex("(a)", $$).IsMatch("")""")]
    [InlineData("""new Regex("(a)", $$).Count("")""")]
    [InlineData("""new Regex("(a)", $$).Replace("", "b")""")]
    [InlineData("""new Regex("(a)", $$).Match("").Value""")]
    [InlineData("""Regex.Count("", "(a)", $$)""")]
    [InlineData("""Regex.EnumerateMatches("", "(a)", $$).MoveNext()""")]
    [InlineData("""Regex.EnumerateSplits("", "(a)", $$).MoveNext()""")]
    [InlineData("""new Regex("(a)", $$).EnumerateMatches("").MoveNext()""")]
    [InlineData("""new Regex("(a)", $$).EnumerateSplits("").MoveNext()""")]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1878")]
    public async Task GroupsAreNotObservable_CodeFix(string expression)
    {
        var sourceCode = CreateCode("{|MA0023:RegexOptions.None|}");
        await new UnsafeCodeFixTest { TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new CodeFixTest
        {
            TestCode = sourceCode,
            FixedCode = CreateCode("RegexOptions.None | RegexOptions.ExplicitCapture"),
            CodeActionEquivalenceKey = "Add RegexOptions.ExplicitCapture",
        }.RunAsync();

        string CreateCode(string options) => $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                object Test() => {{expression.Replace("$$", options + ", default(System.TimeSpan)", StringComparison.Ordinal)}};
            }
            """;
    }

    [Theory]
    // The result exposes the groups
    [InlineData("""Regex.Match("", "(a)", $$).Groups[1].Value""")]
    [InlineData("""Regex.Match("", "(a)", $$).Result("$1")""")]
    [InlineData("""Regex.Match("", "(a)", $$)""")]
    [InlineData("""Regex.Matches("", "(a)", $$)""")]
    [InlineData("""Regex.Matches("", "(a)", $$)[0]""")]
    [InlineData("""Regex.Split("", "(a)", $$)""")]
    [InlineData("""Regex.Replace("", "(a)", "$1", $$)""")]
    [InlineData("""Regex.Replace("", "(a)", "${1}", $$)""")]
    [InlineData("""Regex.Replace("", "(a)", "".Trim(), $$)""")]
    [InlineData("""Regex.Replace("", "(a)", m => m.Groups[1].Value, $$)""")]
    [InlineData("""new Regex("(a)", $$)""")]
    [InlineData("""new Regex("(a)", $$).Match("").Groups[1].Value""")]
    [InlineData("""new Regex("(a)", $$).Split("")""")]
    [InlineData("""new Regex("(a)", $$).Replace("", "$1")""")]
    [InlineData("""new Regex("(a)", $$).GetGroupNumbers()""")]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    public async Task GroupsMayBeObservable_UnsafeCodeFix(string expression)
    {
        var sourceCode = CreateCode("{|MA0023:RegexOptions.None|}");
        await new CodeFixTest { TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeCodeFixTest
        {
            TestCode = sourceCode,
            FixedCode = CreateCode("RegexOptions.None | RegexOptions.ExplicitCapture"),
            CodeActionEquivalenceKey = "Add RegexOptions.ExplicitCapture (may change behavior)",
        }.RunAsync();

        string CreateCode(string options) => $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                object Test() => {{expression.Replace("$$", options + ", default(System.TimeSpan)", StringComparison.Ordinal)}};
            }
            """;
    }

    [Theory]
    // The pattern references a group by its number
    [InlineData("""Regex.IsMatch("", @"(a)\1", $$)""")]
    [InlineData("""Regex.IsMatch("", @"(a)(?<n>b)\1", $$)""")]
    [InlineData("""Regex.IsMatch("", @"(a)\k<1>", $$)""")]
    [InlineData("""Regex.IsMatch("", @"(a)\<1>", $$)""")]
    [InlineData("""Regex.IsMatch("", "(a)?(?(1)b|c)", $$)""")]
    [InlineData("""Regex.IsMatch("", "(a)(?<-1>b)", $$)""")]
    [InlineData("""Regex.IsMatch("", "(a)(?'n-1'b)", $$)""")]
    [InlineData("""new Regex(@"(a)\1", $$).IsMatch("")""")]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    public async Task PatternReferencesGroup_NoCodeFix(string expression)
    {
        var sourceCode = CreateCode("{|MA0023:RegexOptions.None|}");
        await new CodeFixTest { TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeCodeFixTest { TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();

        string CreateCode(string options) => $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                object Test() => {{expression.Replace("$$", options + ", default(System.TimeSpan)", StringComparison.Ordinal)}};
            }
            """;
    }

    [Fact]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    public async Task RegexStoredInField_UnsafeCodeFix()
    {
        var sourceCode = CreateCode("{|MA0023:RegexOptions.None|}");
        await new CodeFixTest { TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeCodeFixTest { TestCode = sourceCode, FixedCode = CreateCode("RegexOptions.None | RegexOptions.ExplicitCapture") }.RunAsync();

        static string CreateCode(string options) => $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                private static readonly Regex LogRegex = new Regex("([a-z]+)", {{options}}, default);

                string Test(string value) => LogRegex.Match(value).Groups[1].Value;
            }
            """;
    }

    // dotnet format applies the fixers that support Fix All
    [Fact]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    public void UnsafeCodeFix_DoesNotSupportFixAll()
    {
        Assert.Null(new Meziantou.Analyzer.Rules.UseRegexExplicitCaptureOptionsUnsafeFixer().GetFixAllProvider());
    }

    [Theory]
    [InlineData("default", "RegexOptions.ExplicitCapture")]
    [InlineData("true ? RegexOptions.Multiline : RegexOptions.None", "(true ? RegexOptions.Multiline : RegexOptions.None) | RegexOptions.ExplicitCapture")]
    [InlineData("options: RegexOptions.Multiline", "options: RegexOptions.Multiline | RegexOptions.ExplicitCapture")]
    public Task IsMatch_OptionsExpression_CodeFix(string options, string fixedOptions)
    {
        var test = CreateTest();
        test.TestCode = CreateCode("{|MA0023:" + options + "|}");
        test.FixedCode = CreateCode(fixedOptions);
        return test.RunAsync();

        static string CreateCode(string options) => $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                bool Test() => Regex.IsMatch("", "(a)", {{options}}, default(System.TimeSpan));
            }
            """;
    }

    [Fact]
    public Task IsMatch_RegexOptions_NamedArguments()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Text.RegularExpressions;
            class TestClass
            {
                void Test()
                {
                    Regex.IsMatch(pattern: "([a-z]+)", input: "test", {|MA0023:options: RegexOptions.None|}, matchTimeout: default);
                }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("([a-z]+)", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase", false)]
    [InlineData("(?<test>[a-z]+)", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase", true)]
    [InlineData("[a-z]+", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase", true)]
    [InlineData("[a-z]+", "RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase", true)]
    [InlineData("[a-z]+", "RegexOptions.ECMAScript", true)]
    [InlineData("([a-z]+)", "RegexOptions.ECMAScript", true)]
    public Task Ctor_RegexOptions(string regex, string options, bool isValid)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            using System.Text.RegularExpressions;
            class TestClass
            {
                void Test()
                {
                    new Regex("{{regex}}", {{MarkOptions(options, isValid)}}, default);
                }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("(?<test>[a-z]+)", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase")]
    [InlineData("[a-z]+", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase")]
    [InlineData("[a-z]+", "RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase")]
    [InlineData("[a-z]+", "RegexOptions.ECMAScript")]
    [InlineData("([a-z]+)", "RegexOptions.ECMAScript")]
    public Task GeneratedRegex_RegexOptions_Valid(string regex, string options)
    {
        var test = CreateTest();
        test.UseFrameworkSourceGenerators = true;
        test.ReferenceAssemblies = ReferenceAssemblies.Net.Net70;
        test.TestCode = $$"""
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [GeneratedRegex("{{regex}}", {{options}}, -1)]
                private static partial Regex Test();
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("([a-z]+)", "RegexOptions.CultureInvariant | RegexOptions.IgnoreCase")]
    public Task GeneratedRegex_RegexOptions_Invalid(string regex, string options)
    {
        var test = CreateTest();
        test.UseFrameworkSourceGenerators = true;
        test.ReferenceAssemblies = ReferenceAssemblies.Net.Net70;
        test.TestCode = $$"""
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [{|MA0023:GeneratedRegex("{{regex}}", {{options}}, -1)|}]
                private static partial Regex Test();
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1642")]
    public Task GeneratedRegex_NonConstantArgument_NoException()
    {
        var test = CreateTest();
        test.ReferenceAssemblies = ReferenceAssemblies.Net.Net70;
        // The argument of the attribute is not a constant, so the code does not compile
        test.CompilerDiagnostics = CompilerDiagnostics.None;
        test.TestCode = """
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [GeneratedRegex(options: RegexOptions.CultureInvariant, pattern: "([a-z]+)", matchTimeoutMilliseconds: M())]
                private static partial Regex Test();

                static int M() => 0;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public async Task GeneratedRegex_RegexOptions_Invalid_UnsafeCodeFix()
    {
        var sourceCode = CreateCode("""{|MA0023:GeneratedRegex("([a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, -1)|}""");
        await new GeneratedRegexCodeFixTest { UseFrameworkSourceGenerators = true, ReferenceAssemblies = ReferenceAssemblies.Net.Net70, TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeGeneratedRegexCodeFixTest
        {
            UseFrameworkSourceGenerators = true,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net70,
            TestCode = sourceCode,
            FixedCode = CreateCode("""GeneratedRegex("([a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, -1)"""),
        }.RunAsync();

        static string CreateCode(string attribute) => $$"""
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [{{attribute}}]
                private static partial Regex Test();
            }
            """;
    }

    [Fact]
    public async Task GeneratedRegex_RegexOptions_NamedArguments_UnsafeCodeFix()
    {
        var sourceCode = CreateCode("""{|MA0023:GeneratedRegex(options: RegexOptions.CultureInvariant, pattern: "([a-z]+)", matchTimeoutMilliseconds: -1)|}""");
        await new GeneratedRegexCodeFixTest { UseFrameworkSourceGenerators = true, ReferenceAssemblies = ReferenceAssemblies.Net.Net70, TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeGeneratedRegexCodeFixTest
        {
            UseFrameworkSourceGenerators = true,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net70,
            TestCode = sourceCode,
            FixedCode = CreateCode("""GeneratedRegex(options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, pattern: "([a-z]+)", matchTimeoutMilliseconds: -1)"""),
        }.RunAsync();

        static string CreateCode(string attribute) => $$"""
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [{{attribute}}]
                private static partial Regex Test();
            }
            """;
    }

    [Fact]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1864")]
    public async Task GeneratedRegex_PatternReferencesGroup_NoCodeFix()
    {
        var sourceCode = """
            using System.Text.RegularExpressions;
            partial class TestClass
            {
                [{|MA0023:GeneratedRegex(@"(a)\1", RegexOptions.None, -1)|}]
                private static partial Regex Test();
            }
            """;
        await new GeneratedRegexCodeFixTest { UseFrameworkSourceGenerators = true, ReferenceAssemblies = ReferenceAssemblies.Net.Net70, TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeGeneratedRegexCodeFixTest { UseFrameworkSourceGenerators = true, ReferenceAssemblies = ReferenceAssemblies.Net.Net70, TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
    }

    [Fact]
    public Task GeneratedRegexProperty_RegexOptions_Valid()
    {
        var test = CreateTest();
        test.UseFrameworkSourceGenerators = true;
        test.ReferenceAssemblies = ReferenceAssemblies.Net.Net90;
        test.TestCode = """
            using System.Text.RegularExpressions;

            partial class TestClass
            {
                [GeneratedRegex("(?<test>[a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, -1)]
                private static partial Regex Test { get; }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task GeneratedRegexProperty_RegexOptions_Invalid()
    {
        var test = CreateTest();
        test.UseFrameworkSourceGenerators = true;
        test.ReferenceAssemblies = ReferenceAssemblies.Net.Net90;
        test.TestCode = """
            using System.Text.RegularExpressions;

            partial class TestClass
            {
                [{|MA0023:GeneratedRegex("([a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, -1)|}]
                private static partial Regex Test { get; }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public async Task GeneratedRegexProperty_RegexOptions_Invalid_UnsafeCodeFix()
    {
        var sourceCode = CreateCode("""{|MA0023:GeneratedRegex("([a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, -1)|}""");
        await new GeneratedRegexCodeFixTest { UseFrameworkSourceGenerators = true, ReferenceAssemblies = ReferenceAssemblies.Net.Net90, TestCode = sourceCode, FixedCode = sourceCode }.RunAsync();
        await new UnsafeGeneratedRegexCodeFixTest
        {
            UseFrameworkSourceGenerators = true,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
            TestCode = sourceCode,
            FixedCode = CreateCode("""GeneratedRegex("([a-z]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, -1)"""),
        }.RunAsync();

        static string CreateCode(string attribute) => $$"""
            using System.Text.RegularExpressions;

            partial class TestClass
            {
                [{{attribute}}]
                private static partial Regex Test { get; }
            }
            """;
    }
}

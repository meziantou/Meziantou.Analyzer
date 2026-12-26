using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using DiagnosticResult = Microsoft.CodeAnalysis.Testing.DiagnosticResult;
using AnalyzerTest = Meziantou.Analyzer.Test.Harness.CSharpAnalyzerTest<
    Meziantou.Analyzer.Rules.FileNameMustMatchTypeNameAnalyzer>;

namespace Meziantou.Analyzer.Test.Rules;

public sealed class FileNameMustMatchTypeNameAnalyzerTests
{
    private static AnalyzerTest CreateTest() => new();

    [Fact]
    public Task DoesNotMatchFileName()
    {
        var test = CreateTest();
        test.TestCode = """
            class {|#0:Sample|}
            {
            }
            """;
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (class Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileNameBeforeDot()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Sample.xaml.cs", """
            class Sample
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileName()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Root\\Foo/Bar.cs", """
            class Bar
            {
            }
            """));

        return test.RunAsync();
    }

    [Theory]
    [InlineData("/Bar.cs")]
    [InlineData("\\Bar.cs")]
    public Task MatchFileName_FileAtRoot(string path)
    {
        var test = CreateTest();
        test.TestState.Sources.Add((path, """
            class Bar
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test0
            {
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName_Generic()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test0<T>
            {
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName_GenericUsingArity()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0`1.cs", """
            class Test0<T>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName_GenericUsingOfT()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0OfT.cs", """
            class Test0<T>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesNotMatchFileName_GenericWithArityGreaterThan1UsingOfT_WithoutConfiguration()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0OfT.cs", """
            class {|MA0048:Test0|}<T1, T2>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName_GenericWithArityGreaterThan1UsingOfT_WithConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.allow_oft_for_all_generic_types", "true");
        test.TestState.Sources.Add(("/0/Test0OfT.cs", """
            class Test0<T1, T2>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesMatchFileName_RecordStructWithArityGreaterThan1UsingOfT_WithConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.allow_oft_for_all_generic_types", "true");
        test.TestState.Sources.Add(("/0/FooOfT.cs", """
            public record struct Foo<T1, T2>(T1 Key, T2 Value);
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task NestedTypeDoesMatchFileName_Ok()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0.cs", """
            class Test0
            {
                class Test1
                {
                }
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Brackets_MatchType()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0{T}.cs", """
            class Test0<T>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Brackets_MatchTypes()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0{TKey,TValue}.cs", """
            class Test0<TKey, TValue>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Brackets_DoesNotMatchTypeCount()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0{TKey}.cs", """
            class {|MA0048:Test0|}<TKey, TValue>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Brackets_DoesNotMatchTypeName()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test0{TKey,TNotSame}.cs", """
            class {|MA0048:Test0|}<TKey, TValue>
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task DoesNotMatchFileNamePrefix_WithoutConfiguration()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Perk.cs", """
            class {|MA0048:PerkQuery|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileNamePrefix_WithModeConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.mode", "Prefix");
        test.TestState.Sources.Add(("/0/Perk.cs", """
            class PerkQuery {}
            class PerkResponse {}
            class PerkHandler {}
            class {|#0:DummyHandler|} {}
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (class DummyHandler), expected file name: a prefix of 'DummyHandler'"));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileNamePrefix_WithLegacyConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.allow_type_name_prefix", "true");
        test.TestState.Sources.Add(("/0/Perk.cs", """
            class PerkQuery {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileNamePrefix_LongestCommonPrefixMode_WithoutLongestCommonPrefixInFileName()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.mode", "LongestCommonPrefix");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|#0:SampleProjectHandler|} {}
            class {|MA0048:SampleProjectQuery|} {}
            class {|MA0048:SampleProjectResponse|} {}
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (class SampleProjectHandler), expected file name: 'SampleProject'"));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileNamePrefix_LongestCommonPrefixMode_WithLongestCommonPrefixInFileName()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.mode", "LongestCommonPrefix");
        test.TestState.Sources.Add(("/0/SampleProject.cs", """
            class SampleProjectHandler {}
            class SampleProjectQuery {}
            class SampleProjectResponse {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchFileNamePrefix_LongestCommonPrefix_WithLegacyConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.allow_type_name_prefix", "true"), ("MA0048.use_longest_type_name_prefix", "true"));
        test.TestState.Sources.Add(("/0/SampleProject.cs", """
            class SampleProjectHandler {}
            class SampleProjectQuery {}
            class SampleProjectResponse {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_class1()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            class {|MA0048:Foo|} {}
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_class2()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            class Test0 {}
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_class3()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            class {|MA0048:Sample|} {}
            class Test0 {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_Enum()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            enum {|MA0048:Foo|} {}
            enum Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_Interface()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            interface {|MA0048:Foo|} {}
            interface Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_Record()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            record {|MA0048:Foo|} {}
            record Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_RecordStruct()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            record struct {|MA0048:Foo|} {}
            record struct Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_Delegate()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            delegate void Test0();
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_DelegateNotMatchingFileName()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            delegate void {|MA0048:Foo|}();
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_Struct()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            struct {|MA0048:Foo|} {}
            struct Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_TypeWithBlockScopedNamespaceDeclaration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace Sample
            {
                struct {|MA0048:Foo|} {}
                struct Bar {}
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task MatchOnlyFirstType_TypeWithFileScopedNamespaceDeclaration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.only_validate_first_type", "true");
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace Sample;
            struct {|MA0048:Foo|} {}
            struct Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingTypeIsFirst()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Sample {}
            class Foo {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingTypeIsLast()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            enum Foo {}
            delegate void Bar();
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingDelegate()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            delegate void Sample();
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingTypeInAnotherNamespace()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            namespace A
            {
                class Foo {}
            }

            namespace B
            {
                class Sample {}
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_QualifiedAndNestedNamespaces()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            namespace A.@class
            {
                class Foo {}

                namespace B.C
                {
                    class Sample {}
                }
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_FileScopedNamespace_NoMatchingType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            namespace A.B;

            class {|MA0048:Foo|} {}
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingGenericType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/SampleOfT.cs", """
            class Foo {}
            class Sample<T> {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_NoMatchingType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|MA0048:Foo|} {}
            class Bar {}
            class Baz {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_NoMatchingType_PartialType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            partial class {|MA0048:Foo|} {}
            partial class Foo {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingNestedType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|MA0048:Foo|}
            {
                class Sample {}
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_MatchingTypeInAnotherFile()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|MA0048:Foo|} {}
            partial class Bar {}
            """));
        test.TestState.Sources.Add(("/0/Bar.cs", """
            partial class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_FileLocalTypesAreIgnored()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            file class Foo {}
            class {|MA0048:Bar|} {}
            file class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_FileLocalTypesAreNotIgnored_WithConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.exclude_file_local_types", "false"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            file class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_ExcludedSymbolNamesAreIgnored()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("dotnet_diagnostic.MA0048.excluded_symbol_names", "Foo|Sample"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            class {|MA0048:Bar|} {}
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_PrefixMode()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.mode", "Prefix"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            class SampleHandler {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_LongestCommonPrefixMode()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.mode", "LongestCommonPrefix"));
        test.TestState.Sources.Add(("/0/SampleProject.cs", """
            enum Foo {}
            class SampleProjectHandler {}
            class SampleProjectQuery {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_LongestCommonPrefixMode_SingleMatchingType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.mode", "LongestCommonPrefix"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            enum Foo {}
            class SampleHandler {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_LongestCommonPrefixMode_NotTheLongestPrefix()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.mode", "LongestCommonPrefix"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            enum {|MA0048:Foo|} {}
            class SampleProjectHandler {}
            class SampleProjectQuery {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_LongestCommonPrefixMode_NoMatchingType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.mode", "LongestCommonPrefix"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            enum {|MA0048:Foo|} {}
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_TopLevelStatements()
    {
        var test = CreateTest();
        test.TestState.OutputKind = OutputKind.ConsoleApplication;
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Program.cs", """
            System.Console.WriteLine();

            class Foo {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_TopLevelStatements_PartialProgram()
    {
        var test = CreateTest();
        test.TestState.OutputKind = OutputKind.ConsoleApplication;
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Program.cs", """
            System.Console.WriteLine();

            class Foo {}
            partial class Program {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_TopLevelStatements_NotMatchingFileName()
    {
        var test = CreateTest();
        test.TestState.OutputKind = OutputKind.ConsoleApplication;
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            System.Console.WriteLine();

            class {|MA0048:Foo|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_TopLevelStatements_ExcludedProgram()
    {
        var test = CreateTest();
        test.TestState.OutputKind = OutputKind.ConsoleApplication;
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("dotnet_diagnostic.MA0048.excluded_symbol_names", "Program"));
        test.TestState.Sources.Add(("/0/Program.cs", """
            System.Console.WriteLine();

            class {|MA0048:Foo|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_ProgramFileWithoutTopLevelStatements()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "Any");
        test.TestState.Sources.Add(("/0/Program.cs", """
            class {|MA0048:Foo|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_ExcludedFileNameParts()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.excluded_file_name_parts", "."));
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class Foo {}
            class SampleTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_All()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "All");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|MA0048:Foo|} {}
            class Sample {}
            class {|MA0048:Bar|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_First()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "First");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class {|MA0048:Foo|} {}
            class Sample {}
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_First_ExcludedFirstType()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "First");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            file class Foo {}
            class Bar {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_IsCaseInsensitive()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "any");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_All_OverridesLegacyConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "All"), ("MA0048.only_validate_first_type", "true"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Sample {}
            class {|MA0048:Foo|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_Any_OverridesLegacyConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "Any"), ("MA0048.only_validate_first_type", "true"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Foo {}
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_InvalidValue_UsesLegacyConfiguration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.types_to_match", "invalid"), ("MA0048.only_validate_first_type", "true"));
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Sample {}
            class Foo {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task TypesToMatch_InvalidValue_UsesDefaultValue()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.types_to_match", "invalid");
        test.TestState.Sources.Add(("/0/Sample.cs", """
            class Sample {}
            class {|MA0048:Foo|} {}
            """));

        return test.RunAsync();
    }

    [Theory]
    [InlineData("Sample")]
    [InlineData("T:MyNamespace.Sample")]
    public Task MatchExcludedSymbolNames_ExactMatch(string value)
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("dotnet_diagnostic.MA0048.excluded_symbol_names", value);
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace MyNamespace {
              class Test0 {}
              class Sample {}
            }
            """));

        return test.RunAsync();
    }

    [Theory]
    [InlineData("Sample1|Sample2")]
    [InlineData("T:MyNamespace.Sample1|T:MyNamespace.Sample2")]
    [InlineData("Sample1|T:MyNamespace.Sample2")]
    public Task MatchExcludedSymbolNames_ExactMatch_Pipe(string value)
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("dotnet_diagnostic.MA0048.excluded_symbol_names", value);
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace MyNamespace {
              class Test0 {}
              class Sample1 {}
              class Sample2 {}
             }
            """));

        return test.RunAsync();
    }

    [Theory]
    [InlineData("Sample*")]
    [InlineData("*ample*")]
    public Task MatchExcludedSymbolNames_WildcardMatch(string value)
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("dotnet_diagnostic.MA0048.excluded_symbol_names", value);
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace MyNamespace {
             class Test0 {}
             class Sample1 {}
             class Sample2 {}
            }
            """));

        return test.RunAsync();
    }

    [Theory]
    [InlineData("Sample*|*1|*2")]
    [InlineData("*ample*|*oo*")]
    [InlineData("T:MyNamespace.Sample*|T:MyNamespace.Foo*")]
    [InlineData("T:MyNamespace.Sample*|Foo*")]
    public Task MatchExcludedSymbolNames_WildcardMatch_Pipe(string value)
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("dotnet_diagnostic.MA0048.excluded_symbol_names", value);
        test.TestState.Sources.Add(("/0/Test0.cs", """
            namespace MyNamespace {
             class Test0 {}
             class Sample1 {}
             class Sample2 {}
             class Foo1 {}
             class Foo2 {}
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task FileLocalTypes()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Dummy.cs", """
            class Dummy
            {
            }

            file class Sample
            {
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task FileLocalTypes_Configuration()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.exclude_file_local_types", "false");
        test.TestState.Sources.Add(("/0/Dummy.cs", """
            class Dummy
            {
            }

            file class {|#0:Sample|}
            {
            }
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (class Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Class()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            class {|#0:Sample|}
            {
            }
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (class Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Struct()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            struct {|#0:Sample|}
            {
            }
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (struct Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Interface()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            interface {|#0:ISample|}
            {
            }
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (interface ISample), expected file name: 'ISample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Enum()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            enum {|#0:Sample|}
            {
                Value1
            }
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (enum Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Record()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            record {|#0:Sample|};
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (record Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_RecordStruct()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            record struct {|#0:Sample|};
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (record struct Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task TypeKindIncludedInMessage_Delegate()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Test.cs", """
            delegate void {|#0:Sample|}();
            """));
        test.ExpectedDiagnostics.Add(new DiagnosticResult("MA0048", DiagnosticSeverity.Warning).WithLocation(0).WithMessage("File name must match type name (delegate Sample), expected file name: 'Sample'"));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_DottedSuffix()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", ".");
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class SampleTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_RazorSegment()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", "razor,.");
        test.TestState.Sources.Add(("/0/Widget.razor.Tests.cs", """
            class WidgetTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_IsCaseInsensitive()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", "razor,.");
        test.TestState.Sources.Add(("/0/Widget.Razor.Tests.cs", """
            class WidgetTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_NotConfigured()
    {
        var test = CreateTest();
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class {|MA0048:SampleTests|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_UnrelatedTypeName()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", ".");
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class {|MA0048:Unrelated|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_StillMatchNameBeforeDot()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", "razor,.");
        test.TestState.Sources.Add(("/0/Sample.xaml.cs", """
            class Sample {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_Generic()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts", ".");
        test.TestState.Sources.Add(("/0/Sample.TestsOfT.cs", """
            class SampleTests<T> {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNameParts_PrefixMode()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.mode", "Prefix"), ("MA0048.excluded_file_name_parts", "."));
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class SampleTestsExtra {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_DottedSuffix()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", @"\.");
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class SampleTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_RazorSegment()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", @"\.(razor\.)?");
        test.TestState.Sources.Add(("/0/Widget.razor.Tests.cs", """
            class WidgetTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_IsCaseInsensitive()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", @"razor|\.");
        test.TestState.Sources.Add(("/0/Widget.Razor.Tests.cs", """
            class WidgetTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_CombinedWithExcludedFileNameParts()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration(("MA0048.excluded_file_name_parts_regex", @"^\d+_"), ("MA0048.excluded_file_name_parts", "."));
        test.TestState.Sources.Add(("/0/01_Sample.Tests.cs", """
            class SampleTests {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_UnrelatedTypeName()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", @"\.");
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class {|MA0048:Unrelated|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_InvalidPatternRemovesNothing()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", "(");
        test.TestState.Sources.Add(("/0/Sample.Tests.cs", """
            class {|MA0048:SampleTests|} {}
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task ExcludedFileNamePartsRegex_StillMatchNameBeforeDot()
    {
        var test = CreateTest();
        test.TestState.SetConfiguration("MA0048.excluded_file_name_parts_regex", @"\.");
        test.TestState.Sources.Add(("/0/Sample.xaml.cs", """
            class Sample {}
            """));

        return test.RunAsync();
    }
}

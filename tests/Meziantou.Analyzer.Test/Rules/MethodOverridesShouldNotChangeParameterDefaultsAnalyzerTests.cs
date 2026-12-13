using Meziantou.Analyzer.Test.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TestBehaviors = Microsoft.CodeAnalysis.Testing.TestBehaviors;
using DiagnosticResult = Microsoft.CodeAnalysis.Testing.DiagnosticResult;
using CodeFixTest = Meziantou.Analyzer.Test.Harness.CSharpCodeFixTest<
    Meziantou.Analyzer.Rules.MethodOverridesShouldNotChangeParameterDefaultsAnalyzer,
    Meziantou.Analyzer.Rules.MethodOverridesShouldNotChangeParameterDefaultsFixer>;

namespace Meziantou.Analyzer.Test.Rules;

public sealed class MethodOverridesShouldNotChangeParameterDefaultsAnalyzerTests
{
    private static CodeFixTest CreateTest() => new();

    private static DiagnosticResult ExpectedChangedDefault(int markupKey, string original, string current) =>
        new DiagnosticResult(RuleIdentifiers.MethodOverridesShouldNotChangeParameterDefaults, DiagnosticSeverity.Warning)
            .WithLocation(markupKey)
            .WithMessage($"Method overrides should not change default values (original: {original}; current: {current})");

    // The parameters of a referenced assembly have no syntax, unlike the ones of a project of the solution
    private static async Task<MetadataReference> CreateLibraryReferenceAsync(string code)
    {
        var references = await AnalyzerTestDefaults.ReferenceAssemblies.ResolveAsync(LanguageNames.CSharp, CancellationToken.None);
        var compilation = CSharpCompilation.Create(
            "Library",
            [CSharpSyntaxTree.ParseText(code)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    [Fact]
    public Task Interface_ExplicitImplementation()
    {
        var test = CreateTest();
        test.TestCode = """
            interface ITest
            {
                void A(int a = 0);
            }

            class Test : ITest
            {
                void ITest.A(int a) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Interface_SameValue()
    {
        var test = CreateTest();
        test.TestCode = """
            interface ITest
            {
                void A(int a = 0);
            }

            class Test : ITest
            {
                public void A(int a = 0) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_SameValue()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                public virtual void A(int a = 0, int b = 1) { }
            }

            class TestDerived : Test
            {
                public override void A(int a = 0, int b = 1) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_DifferentValue()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                public virtual void A(int a = 0, int b = 1) { }
            }

            class TestDerived : Test
            {
                public override void A(int {|#0:a|} = 1, int {|#1:b|} = 2) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "'0'", "'1'"));
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(1, "'1'", "'2'"));
        test.FixedCode = """
            class Test
            {
                public virtual void A(int a = 0, int b = 1) { }
            }

            class TestDerived : Test
            {
                public override void A(int a = 0, int b = 1) { }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("int", "default")]
    [InlineData("int", "0")]
    [InlineData("bool", "false")]
    [InlineData("char", "'\\0'")]
    [InlineData("double", "0.0")]
    [InlineData("System.DayOfWeek", "System.DayOfWeek.Sunday")]
    [InlineData("System.DateTime", "default")]
    [InlineData("int?", "null")]
    [InlineData("string", "null")]
    public Task Override_TypeParameterDefaultValue_SameValue(string type, string value)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            abstract class Test<T>
            {
                public abstract void A(T a = default);
            }

            class TestDerived : Test<{{type}}>
            {
                public override void A({{type}} a = {{value}}) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_TypeParameterDefaultValue_DifferentValue()
    {
        var test = CreateTest();
        test.TestCode = """
            abstract class Test<T>
            {
                public abstract void A(T a = default);
            }

            class TestDerived : Test<int>
            {
                public override void A(int {|#0:a|} = 1) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "null", "'1'"));
        test.FixedCode = """
            abstract class Test<T>
            {
                public abstract void A(T a = default);
            }

            class TestDerived : Test<int>
            {
                public override void A(int a = default) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_TypeParameterDefaultValue_NullableValueType_DifferentValue()
    {
        var test = CreateTest();
        test.TestCode = """
            abstract class Test<T>
            {
                public abstract void A(T a = default);
            }

            class TestDerived : Test<int?>
            {
                public override void A(int? {|#0:a|} = 0) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "null", "'0'"));
        test.FixedCode = """
            abstract class Test<T>
            {
                public abstract void A(T a = default);
            }

            class TestDerived : Test<int?>
            {
                public override void A(int? a = default) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Interface_TypeParameterDefaultValue_SameValue()
    {
        var test = CreateTest();
        test.TestCode = """
            interface ITest<T>
            {
                void A(T a = default);
            }

            class Test : ITest<int>
            {
                public void A(int a = default) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task New_DifferentValue()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                public virtual void A(int a = 0, int b = 1) { }
            }

            class TestDerived : Test
            {
                public void A(int a = 1, int b = 2) { } // no override
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_DifferentValue_OriginalParameterHasNoDefault()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                public virtual void A(int a) { }
            }

            class TestDerived : Test
            {
                public override void A(int {|#0:a|} = 1) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "<no default value>", "'1'"));
        test.FixedCode = """
            class Test
            {
                public virtual void A(int a) { }
            }

            class TestDerived : Test
            {
                public override void A(int a) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_DifferentValue_OverrideParameterHasNoDefault()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                public virtual void A(int a = 0) { }
            }

            class TestDerived : Test
            {
                public override void A(int {|#0:a|}) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "'0'", "<no default value>"));
        test.FixedCode = """
            class Test
            {
                public virtual void A(int a = 0) { }
            }

            class TestDerived : Test
            {
                public override void A(int a = 0) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseParameterFromReferencedAssembly_StructDefaultValue()
    {
        var test = CreateTest();
        test.TestCode = """
            using System;
            using System.IO;
            using System.Threading;
            using System.Threading.Tasks;

            abstract class MyStream : Stream
            {
                public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken {|#0:cancellationToken|}) => default;
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "null", "<no default value>"));
        test.FixedCode = """
            using System;
            using System.IO;
            using System.Threading;
            using System.Threading.Tasks;

            abstract class MyStream : Stream
            {
                public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => default;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseParameterFromReferencedAssembly_BooleanDefaultValue()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Buffers;

            abstract class MyPool : ArrayPool<int>
            {
                public override void Return(int[] array, bool {|#0:clearArray|}) { }
            }
            """;
        test.ExpectedDiagnostics.Add(ExpectedChangedDefault(0, "'False'", "<no default value>"));
        test.FixedCode = """
            using System.Buffers;

            abstract class MyPool : ArrayPool<int>
            {
                public override void Return(int[] array, bool clearArray = false) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueUsesUsingStatic()
    {
        const string BaseCode = """
            using static Consts;

            static class Consts
            {
                public const int Max = 10;
            }

            namespace N
            {
                class Base
                {
                    public virtual void M(int x = Max) { }
                }
            }
            """;

        var test = CreateTest();
        test.TestState.Sources.Add(("Base.cs", BaseCode));
        test.TestState.Sources.Add(("Derived.cs", """
            class Derived : N.Base
            {
                public override void M(int {|MA0061:x|} = 0) { }
            }
            """));
        test.FixedState.Sources.Add(("Base.cs", BaseCode));
        test.FixedState.Sources.Add(("Derived.cs", """
            class Derived : N.Base
            {
                public override void M(int x = 10) { }
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueUsesPrivateConstant()
    {
        var test = CreateTest();
        test.TestCode = """
            class Base
            {
                private const string Value = "a";

                public virtual void M(string x = Value) { }
            }

            class Derived : Base
            {
                public override void M(string {|MA0061:x|} = "b") { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                private const string Value = "a";

                public virtual void M(string x = Value) { }
            }

            class Derived : Base
            {
                public override void M(string x = "a") { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueUsesEnumOfAnotherNamespace()
    {
        const string BaseCode = """
            namespace N
            {
                enum Mode { A, B }

                class Base
                {
                    public virtual void M(Mode x = Mode.B, Mode y = Mode.A | Mode.B) { }
                }
            }
            """;

        var test = CreateTest();
        test.TestState.Sources.Add(("Base.cs", BaseCode));
        test.TestState.Sources.Add(("Derived.cs", """
            class Derived : N.Base
            {
                public override void M(N.Mode {|MA0061:x|}, N.Mode {|MA0061:y|}) { }
            }
            """));
        test.FixedState.Sources.Add(("Base.cs", BaseCode));
        test.FixedState.Sources.Add(("Derived.cs", """
            class Derived : N.Base
            {
                public override void M(N.Mode x = N.Mode.B, N.Mode y = N.Mode.B) { }
            }
            """));

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueIsLiteralExpression_KeepsSourceText()
    {
        var test = CreateTest();
        test.TestCode = """
            class Base
            {
                public virtual void M(int x = -(1 << 4), double y = 1e3, string z = "a" + "b", double w = double.MaxValue) { }
            }

            class Derived : Base
            {
                public override void M(int {|MA0061:x|}, double {|MA0061:y|}, string {|MA0061:z|}, double {|MA0061:w|}) { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                public virtual void M(int x = -(1 << 4), double y = 1e3, string z = "a" + "b", double w = double.MaxValue) { }
            }

            class Derived : Base
            {
                public override void M(int x = -(1 << 4), double y = 1e3, string z = "a" + "b", double w = double.MaxValue) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueBindsInOverride_KeepsSourceText()
    {
        var test = CreateTest();
        test.TestCode = """
            static class Consts
            {
                public const int Max = 10;
            }

            enum Mode { A, B }

            class Base
            {
                public virtual void M(int x = Consts.Max, Mode y = Mode.B) { }
            }

            class Derived : Base
            {
                public override void M(int {|MA0061:x|} = 0, Mode {|MA0061:y|} = Mode.A) { }
            }
            """;
        test.FixedCode = """
            static class Consts
            {
                public const int Max = 10;
            }

            enum Mode { A, B }

            class Base
            {
                public virtual void M(int x = Consts.Max, Mode y = Mode.B) { }
            }

            class Derived : Base
            {
                public override void M(int x = Consts.Max, Mode y = Mode.B) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task InterfaceImplementation_BaseDefaultValueBindsInImplementation_KeepsSourceText()
    {
        var test = CreateTest();
        test.TestCode = """
            static class Consts
            {
                public const int Max = 10;
            }

            interface I
            {
                void M(int x = Consts.Max);
            }

            class C : I
            {
                public void M(int {|MA0061:x|} = 0) { }
            }
            """;
        test.FixedCode = """
            static class Consts
            {
                public const int Max = 10;
            }

            interface I
            {
                void M(int x = Consts.Max);
            }

            class C : I
            {
                public void M(int x = Consts.Max) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_BaseDefaultValueBindsToAnotherValueInOverride()
    {
        var test = CreateTest();
        test.TestCode = """
            class Base
            {
                public const int Max = 10;

                public virtual void M(int x = Max) { }
            }

            class Derived : Base
            {
                private new const int Max = 20;

                public override void M(int {|MA0061:x|} = 0) { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                public const int Max = 10;

                public virtual void M(int x = Max) { }
            }

            class Derived : Base
            {
                private new const int Max = 20;

                public override void M(int x = 10) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public async Task Override_BaseParameterFromReferencedAssembly_ConstantDefaultValues()
    {
        var test = CreateTest();
        test.TestState.AdditionalReferences.Add(await CreateLibraryReferenceAsync("""
            namespace Library
            {
                public enum Mode { A, B, @class }

                public abstract class Base
                {
                    public abstract void M(string text = "a\"b", Mode mode = Mode.B, Mode other = (Mode)5, Mode negative = (Mode)(-1), Mode? nullableMode = Mode.@class, char c = 'x', float f = 1.5f, double d = double.NaN, decimal m = 1.5m, long l = 2, int? i = null, string s = null);
                }
            }
            """));
        test.TestCode = """
            using Library;

            class Derived : Base
            {
                public override void M(string {|MA0061:text|}, Mode {|MA0061:mode|}, Mode {|MA0061:other|}, Mode {|MA0061:negative|}, Mode? {|MA0061:nullableMode|}, char {|MA0061:c|}, float {|MA0061:f|}, double {|MA0061:d|}, decimal {|MA0061:m|}, long {|MA0061:l|}, int? {|MA0061:i|}, string {|MA0061:s|}) { }
            }
            """;
        test.FixedCode = """
            using Library;

            class Derived : Base
            {
                public override void M(string text = "a\"b", Mode mode = Mode.B, Mode other = (Mode)5, Mode negative = (Mode)(-1), Mode? nullableMode = Mode.@class, char c = 'x', float f = 1.5F, double d = double.NaN, decimal m = 1.5M, long l = 2L, int? i = null, string s = null) { }
            }
            """;

        await test.RunAsync();
    }

    [Fact]
    [Trait("Issue", "https://github.com/meziantou/Meziantou.Analyzer/issues/1853")]
    public Task Override_FollowingParametersHaveNoDefaultValue_FixesFollowingParameters()
    {
        var test = CreateTest();
        // Setting only the default value of the first parameter does not compile (CS1737)
        test.NumberOfIncrementalIterations = 1;
        test.TestCode = """
            class Base
            {
                public virtual void M(int a, int x = -(1 << 4), double y = 1e3, string z = "a", params int[] w) { }
            }

            class Derived : Base
            {
                public override void M(int a, int {|MA0061:x|}, double {|MA0061:y|}, string {|MA0061:z|}, params int[] w) { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                public virtual void M(int a, int x = -(1 << 4), double y = 1e3, string z = "a", params int[] w) { }
            }

            class Derived : Base
            {
                public override void M(int a, int x = -(1 << 4), double y = 1e3, string z = "a", params int[] w) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_OriginalParametersHaveNoDefault_FixAll()
    {
        var test = CreateTest();
        test.TestCode = """
            class Base
            {
                public virtual void M(int x, int y, int z) { }
            }

            class Derived : Base
            {
                public override void M(int {|MA0061:x|} = 0, int {|MA0061:y|} = 1, int {|MA0061:z|} = 2) { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                public virtual void M(int x, int y, int z) { }
            }

            class Derived : Base
            {
                public override void M(int x, int y, int z) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Override_PrecedingParameterHasDefaultValue_RemovesPrecedingDefaultValue()
    {
        var test = CreateTest();
        // Removing only the default value of the second parameter does not compile (CS1737)
        test.TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        test.TestCode = """
            class Base
            {
                public virtual void M(int x, int y) { }
            }

            class Derived : Base
            {
                public override void M(
            #pragma warning disable MA0061
                    int x = 0,
            #pragma warning restore MA0061
                    int {|MA0061:y|} = 0) { }
            }
            """;
        test.FixedCode = """
            class Base
            {
                public virtual void M(int x, int y) { }
            }

            class Derived : Base
            {
                public override void M(
            #pragma warning disable MA0061
                    int x,
            #pragma warning restore MA0061
                    int y) { }
            }
            """;

        return test.RunAsync();
    }
}

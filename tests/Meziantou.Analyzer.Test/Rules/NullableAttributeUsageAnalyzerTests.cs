using AnalyzerTest = Meziantou.Analyzer.Test.Harness.CSharpAnalyzerTest<
    Meziantou.Analyzer.Rules.NullableAttributeUsageAnalyzer>;

namespace Meziantou.Analyzer.Test.Rules;

public sealed class NullableAttributeUsageAnalyzerTests
{
    private static AnalyzerTest CreateTest() => new();

    [Fact]
    public Task ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                [return: {|MA0068:System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute("unknown")|}]
                public void A(string a) { }
            }

            namespace System.Diagnostics.CodeAnalysis
            {
                using System;

                [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true, Inherited = false)]
                public class NotNullIfNotNullAttribute : System.Attribute
                {
                    public NotNullIfNotNullAttribute (string parameterName) => throw null;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ParameterExists()
    {
        var test = CreateTest();
        test.TestCode = """
            class Test
            {
                [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute("a")]
                public void A(string a) { }
            }

            namespace System.Diagnostics.CodeAnalysis
            {
                using System;

                [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true, Inherited = false)]
                public class NotNullIfNotNullAttribute : System.Attribute
                {
                    public NotNullIfNotNullAttribute (string parameterName) => throw null;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Parameter_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public void A(string? a, [{|MA0068:NotNullIfNotNull("unknown")|}] out string? b) => b = a;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Parameter_ParameterExists()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public void A(string? a, [NotNullIfNotNull(nameof(a))] out string? b) => b = a;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Property_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [{|MA0068:NotNullIfNotNull("unknown")|}]
                public string? A => null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Property_ValueParameterOfTheSetter()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [NotNullIfNotNull("value")]
                public string? A { get; set; }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Property_ValueParameterOfAGetOnlyProperty()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [{|MA0068:NotNullIfNotNull("value")|}]
                public string? A => null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Indexer_ParameterExists()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [NotNullIfNotNull(nameof(key))]
                public string? this[string? key] => key;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Indexer_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [{|MA0068:NotNullIfNotNull("unknown")|}]
                public string? this[string? key] => key;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task IndexerParameter_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public string? this[[{|MA0068:NotNullIfNotNull("unknown")|}] string? key] => key;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task PropertyAccessor_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public string? A { [return: {|MA0068:NotNullIfNotNull("unknown")|}] get => null; }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ExtensionBlock_ParameterExists_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            static class Extensions
            {
                extension(object? obj)
                {
                    [return: NotNullIfNotNull(nameof(obj))]
                    public object? DoSomething() => obj;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ExtensionBlock_ParameterDoesNotExist_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            static class Extensions
            {
                extension(object? obj)
                {
                    [return: {|MA0068:NotNullIfNotNull("unknown")|}]
                    public object? DoSomething() => obj;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ExtensionBlock_Property_ParameterExists_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            static class Extensions
            {
                extension(object? obj)
                {
                    [NotNullIfNotNull(nameof(obj))]
                    public object? Value => obj;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ExtensionBlock_Property_ParameterDoesNotExist_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            static class Extensions
            {
                extension(object? obj)
                {
                    [{|MA0068:NotNullIfNotNull("unknown")|}]
                    public object? Value => obj;
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task ExtensionBlock_Parameter_ParameterExists_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            static class Extensions
            {
                extension(object? obj)
                {
                    public void DoSomething([NotNullIfNotNull(nameof(obj))] out object? result) => result = obj;
                }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("void")]
    [InlineData("string")]
    [InlineData("bool?")]
    [InlineData("System.Threading.Tasks.Task<bool>")]
    public Task NotNullWhen_NonBooleanReturnType_Diagnostic(string returnType)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            using System.Diagnostics.CodeAnalysis;

            abstract class Test
            {
                public abstract {{returnType}} A([{|MA0246:NotNullWhen(true)|}] string? value);
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_BooleanReturnType_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public bool TryGetValue([NotNullWhen(true)] out string? value) => (value = "") is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MaybeNullWhen_VoidReturnType_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public void A([{|MA0246:MaybeNullWhen(false)|}] string? value) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MaybeNullWhen_BooleanReturnType_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public bool TryGetValue([MaybeNullWhen(false)] out string value) => (value = "") is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_Constructor_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public Test([{|MA0246:NotNullWhen(true)|}] string? value) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_MultipleParameters_Diagnostics()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Outer
            {
                class Inner
                {
                    public void A([{|MA0246:NotNullWhen(true)|}] string? first, [{|MA0246:MaybeNullWhen(false)|}] string? second) { }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_IndexerParameter_NonBooleanIndexer_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public string this[[{|MA0246:NotNullWhen(true)|}] string? key] => "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_IndexerParameter_BooleanIndexer_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public bool this[[NotNullWhen(true)] string? key] => key is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_Delegate_NonBooleanReturnType_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            delegate void A([{|MA0246:NotNullWhen(true)|}] string? value);
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task Delegate_ParameterDoesNotExist()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            [return: {|MA0068:NotNullIfNotNull("unknown")|}]
            delegate string? A(string? value);
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_Delegate_BooleanReturnType_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            delegate bool A([NotNullWhen(true)] string? value);
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task NotNullWhen_UserDefinedAttribute_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            class NotNullWhenAttribute : System.Attribute
            {
                public NotNullWhenAttribute(bool returnValue) { }
            }

            class Test
            {
                public void A([NotNullWhen(true)] string? value) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_VoidMethod_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                [{|MA0246:MemberNotNullWhen(true, nameof(_value))|}]
                public void A() => _value = "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_BooleanMethod_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                [MemberNotNullWhen(true, nameof(_value))]
                public bool A() => (_value = "") is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_BooleanProperty_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                [MemberNotNullWhen(true, nameof(_value))]
                public bool HasValue => _value is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_NullableBooleanProperty_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                [{|MA0246:MemberNotNullWhen(true, nameof(_value))|}]
                public bool? HasValue => _value is not null;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_SetAccessor_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                public bool HasValue
                {
                    [MemberNotNullWhen(true, nameof(_value))]
                    get => _value is not null;
                    [{|MA0246:MemberNotNullWhen(true, nameof(_value))|}]
                    set { }
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_EmptyMemberList_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [{|MA0247:MemberNotNull()|}]
                public void A() { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_EmptyMemberList_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [{|MA0247:MemberNotNullWhen(true)|}]
                public bool A() => true;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_StaticMethod_InstanceField_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private string? _value;

                [{|MA0247:MemberNotNull(nameof(_value))|}]
                public static void A() { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_StaticMethod_MultipleMembers_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private static string? _static;
                private string? _instance;

                [{|MA0247:MemberNotNull(nameof(_static), nameof(_instance))|}]
                public static void A() => _static = "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNullWhen_StaticProperty_InstanceProperty_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public string? Value { get; set; }

                [{|MA0247:MemberNotNullWhen(true, nameof(Value))|}]
                public static bool HasValue => true;
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_StaticMethod_InheritedInstanceField_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Base
            {
                protected string? _value;
            }

            class Test : Base
            {
                [{|MA0247:MemberNotNull(nameof(_value))|}]
                public static void A() { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_StaticMethod_StaticField_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private static string? _value;

                [MemberNotNull(nameof(_value))]
                public static void A() => _value = "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_InstanceMethod_StaticField_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                private static string? _value;

                [MemberNotNull(nameof(_value))]
                public void A() => _value = "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_InstanceMethod_InstanceMembers_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Base
            {
                protected string? _inherited;
            }

            class Test : Base
            {
                private string? _value;

                public string? Value { get; set; }

                [MemberNotNull(nameof(_value), nameof(Value), nameof(_inherited))]
                public void A()
                {
                    _value = "";
                    Value = "";
                    _inherited = "";
                }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task MemberNotNull_UnknownMember_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                [MemberNotNull("unknown")]
                public static void A() { }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("string?")]
    [InlineData("int")]
    [InlineData("object")]
    public Task DoesNotReturnIf_NonBooleanParameter_Diagnostic(string parameterType)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public void A([{|MA0248:DoesNotReturnIf(true)|}] {{parameterType}} value) { }
            }
            """;

        return test.RunAsync();
    }

    [Theory]
    [InlineData("bool")]
    [InlineData("bool?")]
    public Task DoesNotReturnIf_BooleanParameter_NoDiagnostic(string parameterType)
    {
        var test = CreateTest();
        test.TestCode = $$"""
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public static void A([DoesNotReturnIf(false)] {{parameterType}} condition) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task DoesNotReturnIf_MultipleParameters_Diagnostics()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public void A([{|MA0248:DoesNotReturnIf(true)|}] string? first, [DoesNotReturnIf(true)] bool second, [{|MA0248:DoesNotReturnIf(false)|}] int third) { }
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task DoesNotReturnIf_IndexerParameter_Diagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            using System.Diagnostics.CodeAnalysis;

            class Test
            {
                public string this[[{|MA0248:DoesNotReturnIf(true)|}] int index] => "";
            }
            """;

        return test.RunAsync();
    }

    [Fact]
    public Task DoesNotReturnIf_UserDefinedAttribute_NoDiagnostic()
    {
        var test = CreateTest();
        test.TestCode = """
            class DoesNotReturnIfAttribute : System.Attribute
            {
                public DoesNotReturnIfAttribute(bool parameterValue) { }
            }

            class Test
            {
                public void A([DoesNotReturnIf(true)] string? value) { }
            }
            """;

        return test.RunAsync();
    }
}

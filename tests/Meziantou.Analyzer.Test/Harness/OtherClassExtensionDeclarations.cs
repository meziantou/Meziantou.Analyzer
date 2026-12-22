namespace Meziantou.Analyzer.Test.Harness;

/// <summary>
/// Declares an extension member applicable to any receiver, in a class that is not the class of the extension method
/// called by the test (<c>SampleExtensions</c>). The rules looking for an overload of an extension method only search its
/// class and its receiver, so these members are not candidates. The lookup of the members of the class of the extension
/// method must not return them either, as Roslyn reduces such members to a static class.
/// </summary>
internal static class OtherClassExtensionDeclarations
{
    public const string ClassicObject = nameof(ClassicObject);
    public const string ClassicGeneric = nameof(ClassicGeneric);
    public const string BlockObject = nameof(BlockObject);
    public const string BlockGeneric = nameof(BlockGeneric);
    public const string BlockStaticMemberOfExtensionClass = nameof(BlockStaticMemberOfExtensionClass);

    public static string Declare(string shape, string returnType, string name, string parameters)
    {
        return shape switch
        {
            ClassicObject => $$"""
                static class OtherExtensions
                {
                    public static {{returnType}} {{name}}(this object receiver{{(parameters.Length > 0 ? ", " : "")}}{{parameters}}) => throw null;
                }
                """,
            ClassicGeneric => $$"""
                static class OtherExtensions
                {
                    public static {{returnType}} {{name}}<T>(this T receiver{{(parameters.Length > 0 ? ", " : "")}}{{parameters}}) => throw null;
                }
                """,
            BlockObject => $$"""
                static class OtherExtensions
                {
                    extension(object receiver)
                    {
                        public {{returnType}} {{name}}({{parameters}}) => throw null;
                    }
                }
                """,
            BlockGeneric => $$"""
                static class OtherExtensions
                {
                    extension<T>(T receiver)
                    {
                        public {{returnType}} {{name}}({{parameters}}) => throw null;
                    }
                }
                """,
            BlockStaticMemberOfExtensionClass => $$"""
                static class OtherExtensions
                {
                    extension(SampleExtensions)
                    {
                        public static {{returnType}} {{name}}({{parameters}}) => throw null;
                    }
                }
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}

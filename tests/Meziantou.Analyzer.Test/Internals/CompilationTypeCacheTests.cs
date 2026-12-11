using System.Runtime.InteropServices;
using Meziantou.Analyzer.Internals;
using Meziantou.Framework.Roslyn;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Meziantou.Analyzer.Test.Internals;

public sealed class CompilationTypeCacheTests
{
    private static readonly PortableExecutableReference[] FrameworkReferences = GetFrameworkReferences();

    // The source of the compilation, and of the libraries it references, declare the same types in several assemblies,
    // as polyfill packages do, so the results depend on the visibility of the types and on where they are declared
    private static readonly Lazy<CSharpCompilation> Compilation = new(() => CreateCompilation(
        """
        namespace Sample
        {
            public class Generic<T> { public class Nested { } }
            file class FileLocal { }
        }

        namespace Shared
        {
            internal class DeclaredInCompilationAndLibrary { }
        }
        """,
        CreateLibrary("Library1", """
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Test")]

            namespace System.Runtime.CompilerServices
            {
                internal static class IsExternalInit { }
            }

            namespace Shared
            {
                public class DeclaredInTwoLibraries { }
                public class DeclaredInCompilationAndLibrary { }
                public class OnlyInLibrary1 { public class Nested { } }
                internal class InternalVisibleToCompilation { }
                public class Outer { private class PrivateNested { } }
            }
            """),
        CreateLibrary("Library2", """
            namespace System.Runtime.CompilerServices
            {
                internal static class IsExternalInit { }
            }

            namespace Shared
            {
                public class DeclaredInTwoLibraries { }
                internal class InternalNotVisibleToCompilation { }
            }
            """)));

    [Theory]
    [InlineData("System.String")]
    [InlineData("System.Collections.Generic.List`1")]
    [InlineData("System.Collections.Generic.List`1+Enumerator")]
    [InlineData("System.Collections.Generic.Dictionary`2+KeyCollection+Enumerator")]
    [InlineData("System.Collections.Generic.List")]
    [InlineData("System.Runtime.CompilerServices.IsExternalInit")]
    [InlineData("System.Threading.Lock")]
    [InlineData("Sample.Generic`1")]
    [InlineData("Sample.Generic`1+Nested")]
    [InlineData("Sample.Generic")]
    [InlineData("Shared.DeclaredInTwoLibraries")]
    [InlineData("Shared.DeclaredInCompilationAndLibrary")]
    [InlineData("Shared.OnlyInLibrary1")]
    [InlineData("Shared.OnlyInLibrary1+Nested")]
    [InlineData("Shared.InternalVisibleToCompilation")]
    [InlineData("Shared.InternalNotVisibleToCompilation")]
    [InlineData("Shared.Outer+PrivateNested")]
    [InlineData("Missing.Type")]
    [InlineData("Missing.Type`1")]
    [InlineData("Type")]
    [InlineData("")]
    public void ReturnsTheSameTypesAsRoslyn(string metadataName)
    {
        AssertSameTypes(Compilation.Value, metadataName);
    }

    [Fact]
    public void ReturnsTheSameTypesAsRoslyn_FileLocalType()
    {
        var compilation = Compilation.Value;
        var fileLocalType = compilation.GetSymbolsWithName("FileLocal", SymbolFilter.Type, TestContext.Current.CancellationToken).OfType<INamedTypeSymbol>().Single();
        var metadataName = fileLocalType.ContainingNamespace.ToDisplayString() + "." + fileLocalType.MetadataName;

        Assert.NotNull(compilation.GetTypeByMetadataName(metadataName));
        AssertSameTypes(compilation, metadataName);
    }

    [Fact]
    public void ReturnsTheSameTypesAsRoslyn_ManyLookups()
    {
        // Roslyn only keeps the last 50 results, so the lookups are repeated after the cache of Roslyn is full
        var compilation = CreateCompilation("class Sample { }");
        var metadataNames = typeof(object).Assembly.GetExportedTypes().Select(type => type.FullName!).Take(200).ToArray();
        for (var i = 0; i < 2; i++)
        {
            foreach (var metadataName in metadataNames)
            {
                AssertSameTypes(compilation, metadataName);
            }
        }
    }

    [Fact]
    public void ReturnsTheSameTypesAsRoslyn_TypesDeclaredInCompilation()
    {
        // The compilation is only searched when it declares a type with the name of the top-level type, so all the kinds of types must be found
        var compilation = CreateCompilation("""
            System.Console.WriteLine();

            class GlobalClass { }
            struct GlobalStruct { }
            record GlobalRecord;
            enum GlobalEnum { }
            delegate void GlobalDelegate();

            namespace System
            {
                public readonly struct Index { }
                public static class StringExtensions { extension(string value) { public bool IsEmpty => value.Length is 0; } }
            }

            namespace Sample.Nested
            {
                interface IInterface<T> { }
                record struct Pair<T1, T2>(T1 First, T2 Second);
                partial class Partial { }
                partial class Partial { public class Inner<T> { } }
            }
            """);

        string[] metadataNames =
        [
            "Program", "GlobalClass", "GlobalStruct", "GlobalRecord", "GlobalEnum", "GlobalDelegate",
            "System.Index", "System.StringExtensions", "System.String",
            "Sample.Nested.IInterface`1", "Sample.Nested.IInterface", "Sample.Nested.Pair`2", "Sample.Nested.Pair",
            "Sample.Nested.Partial", "Sample.Nested.Partial+Inner`1", "Sample.Nested.Partial+Missing", "Sample.Nested.Missing",
        ];
        foreach (var metadataName in metadataNames)
        {
            AssertSameTypes(compilation, metadataName);
        }

        Assert.NotNull(compilation.GetCachedTypeByMetadataName("Program"));
        Assert.Same(compilation.Assembly, compilation.GetCachedTypeByMetadataName("System.Index")?.ContainingAssembly);
    }

    [Fact]
    public void ReturnsTheSameTypesAsRoslyn_CompilationsSharingReferences()
    {
        // The types of the references are cached for the compilations that share their references, while each compilation declares its own types
        var library = CreateLibrary("Library", """
            namespace Shared
            {
                public class DeclaredInLibrary { public class Nested { } }
                public class DeclaredInCompilationAndLibrary { public class Nested { } }
                public class Outer { private class PrivateNested { } }
            }
            """);
        var declaringCompilation = CreateCompilation("""
            namespace Shared
            {
                public class DeclaredInCompilationAndLibrary { }
                public class DeclaredInCompilation { }
            }
            """, library);
        var compilation = declaringCompilation.ReplaceSyntaxTree(declaringCompilation.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText("class Sample { }", cancellationToken: TestContext.Current.CancellationToken));
        var aliasedCompilation = compilation.WithReferences([.. FrameworkReferences, library.WithAliases(["Alias"])]);
        Compilation[] compilations =
        [
            compilation,
            declaringCompilation,
            compilation.WithOptions(compilation.Options.WithMetadataImportOptions(MetadataImportOptions.All)),
            aliasedCompilation,
            aliasedCompilation.ReplaceSyntaxTree(aliasedCompilation.SyntaxTrees.Single(), declaringCompilation.SyntaxTrees.Single()),
        ];

        Assert.Same(ImmutableCollectionsMarshal.AsArray(compilation.ExternalReferences), ImmutableCollectionsMarshal.AsArray(declaringCompilation.ExternalReferences));
        foreach (var currentCompilation in compilations)
        {
            foreach (var metadataName in (string[])["System.String", "Shared.DeclaredInLibrary", "Shared.DeclaredInLibrary+Nested", "Shared.DeclaredInCompilationAndLibrary", "Shared.DeclaredInCompilationAndLibrary+Nested", "Shared.DeclaredInCompilation", "Shared.Outer+PrivateNested"])
            {
                AssertSameTypes(currentCompilation, metadataName);
            }
        }
    }

    private static void AssertSameTypes(Compilation compilation, string metadataName)
    {
        Assert.Equal<ISymbol?>(compilation.GetTypeByMetadataName(metadataName), compilation.GetCachedTypeByMetadataName(metadataName), SymbolEqualityComparer.Default);
        Assert.Equal<ISymbol>(compilation.GetTypesByMetadataName(metadataName), compilation.GetCachedTypesByMetadataName(metadataName), SymbolEqualityComparer.Default);
        Assert.Equal<ISymbol?>(compilation.GetBestTypeByMetadataName(metadataName), compilation.GetCachedBestTypeByMetadataName(metadataName), SymbolEqualityComparer.Default);
    }

    private static CSharpCompilation CreateCompilation(string source, params MetadataReference[] references)
    {
        return CSharpCompilation.Create(
            assemblyName: "Test",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            references: [.. FrameworkReferences, .. references],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static PortableExecutableReference CreateLibrary(string assemblyName, string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            references: FrameworkReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static PortableExecutableReference[] GetFrameworkReferences()
    {
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();
    }
}

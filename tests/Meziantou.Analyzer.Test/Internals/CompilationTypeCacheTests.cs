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

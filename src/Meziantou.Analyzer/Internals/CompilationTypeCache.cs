// This file wraps the type lookups that BannedSymbols.Analyzers.txt bans, so the analyzers use the cached ones
#pragma warning disable RS0030 // Do not use banned APIs
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Caches the types looked up by metadata name, for all the analyzers of a compilation.
/// <para>
/// <see cref="Compilation.GetTypeByMetadataName(string)"/> and <see cref="Compilation.GetTypesByMetadataName(string)"/> search
/// the compilation and all its references, and only keep their last 50 results, while the analyzers look up hundreds of types
/// when a compilation starts. Most lookups therefore search all the references again, which is the main cost of starting the
/// analysis of a compilation, and the IDE creates a new compilation on every edit.
/// </para>
/// </summary>
internal static class CompilationTypeCache
{
    private static readonly ConditionalWeakTable<Compilation, Cache> Caches = new();

    /// <summary>Same as <see cref="Compilation.GetTypeByMetadataName(string)"/>, whose result is cached for the compilation.</summary>
    public static INamedTypeSymbol? GetCachedTypeByMetadataName(this Compilation compilation, string fullyQualifiedMetadataName)
    {
        return GetCache(compilation).GetType(fullyQualifiedMetadataName);
    }

    /// <summary>Same as <see cref="Compilation.GetTypesByMetadataName(string)"/>, whose result is cached for the compilation.</summary>
    public static ImmutableArray<INamedTypeSymbol> GetCachedTypesByMetadataName(this Compilation compilation, string fullyQualifiedMetadataName)
    {
        return GetCache(compilation).GetTypes(fullyQualifiedMetadataName);
    }

    /// <summary>
    /// Same as <c>Meziantou.Framework.Roslyn.CompilationExtensions.GetBestTypeByMetadataName</c>, whose result is cached for the compilation:
    /// the type declared in the compilation, or the only type of the references that is visible from the compilation.
    /// </summary>
    public static INamedTypeSymbol? GetCachedBestTypeByMetadataName(this Compilation compilation, string fullyQualifiedMetadataName)
    {
        return GetCache(compilation).GetBestType(fullyQualifiedMetadataName);
    }

    private static Cache GetCache(Compilation compilation) => Caches.GetValue(compilation, static compilation => new Cache(compilation));

    private sealed class Cache
    {
        private readonly Compilation _compilation;
        private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _type = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, ImmutableArray<INamedTypeSymbol>> _types = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _bestType = new(StringComparer.Ordinal);
        private readonly Func<string, INamedTypeSymbol?> _getType;
        private readonly Func<string, ImmutableArray<INamedTypeSymbol>> _getTypes;
        private readonly Func<string, INamedTypeSymbol?> _getBestType;

        public Cache(Compilation compilation)
        {
            _compilation = compilation;
            _getType = compilation.GetTypeByMetadataName;
            _getTypes = GetTypesCore;
            _getBestType = GetBestTypeCore;
        }

        public INamedTypeSymbol? GetType(string fullyQualifiedMetadataName) => _type.GetOrAdd(fullyQualifiedMetadataName, _getType);

        public ImmutableArray<INamedTypeSymbol> GetTypes(string fullyQualifiedMetadataName) => _types.GetOrAdd(fullyQualifiedMetadataName, _getTypes);

        public INamedTypeSymbol? GetBestType(string fullyQualifiedMetadataName) => _bestType.GetOrAdd(fullyQualifiedMetadataName, _getBestType);

        /// <summary>
        /// Same search as <see cref="Compilation.GetTypesByMetadataName(string)"/>: the compilation, the core library, then the other references.
        /// <see cref="IAssemblySymbol.GetTypeByMetadataName(string)"/> parses the name on every call, so the references that do not declare
        /// a type with the name of the top-level type are skipped, using <see cref="IAssemblySymbol.TypeNames"/>, which contains the names of
        /// the types they declare. The metadata names of the <see langword="file"/> types, which start with <c>&lt;</c>, are not in it.
        /// </summary>
        private ImmutableArray<INamedTypeSymbol> GetTypesCore(string fullyQualifiedMetadataName)
        {
            var (topLevelTypeName, unmangledTopLevelTypeName) = GetTopLevelTypeNames(fullyQualifiedMetadataName);
            var canSkipAssemblies = topLevelTypeName is not ['<', ..];

            var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            AddType(_compilation.Assembly);

            var coreAssembly = _compilation.ObjectType.ContainingAssembly;
            if (!ReferenceEquals(coreAssembly, _compilation.Assembly))
            {
                AddType(coreAssembly);
            }

            foreach (var assembly in _compilation.SourceModule.ReferencedAssemblySymbols)
            {
                if (!ReferenceEquals(assembly, coreAssembly))
                {
                    AddType(assembly);
                }
            }

            return builder.ToImmutable();

            void AddType(IAssemblySymbol assembly)
            {
                if (canSkipAssemblies && !ReferenceEquals(assembly, _compilation.Assembly) && !MightDeclareType(assembly.TypeNames, topLevelTypeName, unmangledTopLevelTypeName))
                    return;

                if (assembly.GetTypeByMetadataName(fullyQualifiedMetadataName) is { } type)
                {
                    builder.Add(type);
                }
            }
        }

        private INamedTypeSymbol? GetBestTypeCore(string fullyQualifiedMetadataName)
        {
            INamedTypeSymbol? type = null;
            foreach (var currentType in GetTypes(fullyQualifiedMetadataName))
            {
                if (ReferenceEquals(currentType.ContainingAssembly, _compilation.Assembly))
                    return currentType;

                switch (GetResultantVisibility(currentType))
                {
                    case SymbolVisibility.Public:
                    case SymbolVisibility.Internal when currentType.ContainingAssembly.GivesAccessTo(_compilation.Assembly):
                        break;

                    default:
                        continue;
                }

                // Multiple visible types with the same metadata name are present
                if (type is not null)
                    return null;

                type = currentType;
            }

            return type;
        }

        private static bool MightDeclareType(ICollection<string> typeNames, string topLevelTypeName, string unmangledTopLevelTypeName)
        {
            return typeNames.Contains(unmangledTopLevelTypeName) || (!ReferenceEquals(topLevelTypeName, unmangledTopLevelTypeName) && typeNames.Contains(topLevelTypeName));
        }

        /// <summary>
        /// Gets the name of the top-level type of a metadata name, such as <c>List`1</c> for <c>System.Collections.Generic.List`1+Enumerator</c>,
        /// and the same name without the arity, such as <c>List</c>.
        /// </summary>
        private static (string TopLevelTypeName, string UnmangledTopLevelTypeName) GetTopLevelTypeNames(string fullyQualifiedMetadataName)
        {
            var name = fullyQualifiedMetadataName;
            var nestedTypeSeparatorIndex = name.IndexOf('+', StringComparison.Ordinal);
            if (nestedTypeSeparatorIndex >= 0)
            {
                name = name[..nestedTypeSeparatorIndex];
            }

            var namespaceSeparatorIndex = name.LastIndexOf(".", StringComparison.Ordinal);
            if (namespaceSeparatorIndex >= 0)
            {
                name = name[(namespaceSeparatorIndex + 1)..];
            }

            var aritySeparatorIndex = name.LastIndexOf("`", StringComparison.Ordinal);
            return aritySeparatorIndex >= 0 ? (name, name[..aritySeparatorIndex]) : (name, name);
        }

        // Same as Meziantou.Framework.Roslyn, which comes from
        // https://github.com/dotnet/roslyn/blob/d2ff1d83e8fde6165531ad83f0e5b1ae95908289/src/Workspaces/SharedUtilitiesAndExtensions/Compiler/Core/Extensions/ISymbolExtensions.cs#L28-L73
        private static SymbolVisibility GetResultantVisibility(ISymbol symbol)
        {
            var visibility = SymbolVisibility.Public;
            for (var current = symbol; current is not null && current.Kind is not SymbolKind.Namespace; current = current.ContainingSymbol)
            {
                switch (current.DeclaredAccessibility)
                {
                    case Accessibility.NotApplicable:
                    case Accessibility.Private:
                        return SymbolVisibility.Private;

                    case Accessibility.Internal:
                    case Accessibility.ProtectedAndInternal:
                        visibility = SymbolVisibility.Internal;
                        break;
                }
            }

            return visibility;
        }

        private enum SymbolVisibility
        {
            Public,
            Internal,
            Private,
        }
    }
}

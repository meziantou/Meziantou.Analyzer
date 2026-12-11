// This file wraps the type lookups that BannedSymbols.Analyzers.txt bans, so the analyzers use the cached ones
#pragma warning disable RS0030 // Do not use banned APIs
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Caches the types looked up by metadata name, for all the analyzers of a compilation.
/// <para>
/// <see cref="Compilation.GetTypeByMetadataName(string)"/> and <see cref="Compilation.GetTypesByMetadataName(string)"/> search
/// the compilation and all its references, and only keep their last 50 results, while the analyzers look up hundreds of types
/// when a compilation starts. Most lookups therefore search all the references again, which is the main cost of starting the
/// analysis of a compilation, and the IDE creates a new compilation on every edit.
/// </para>
/// <para>
/// The types declared by the references do not depend on the source code, so they are also cached for the references, which
/// the compilations created from one another share, such as the compilations the IDE creates on every edit.
/// </para>
/// </summary>
internal static class CompilationTypeCache
{
    private static readonly ConditionalWeakTable<Compilation, Cache> Caches = new();
    private static readonly ConditionalWeakTable<MetadataReference[], ReferenceCache> ReferenceCaches = new();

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

    /// <summary>
    /// Indicates whether an assembly might declare the top-level type of a metadata name, using <see cref="IAssemblySymbol.TypeNames"/>,
    /// which contains the names of the types it declares. The metadata names of the <see langword="file"/> types, which start with <c>&lt;</c>,
    /// are not in it, so these types might always be declared.
    /// </summary>
    private static bool MightDeclareType(ICollection<string> typeNames, string fullyQualifiedMetadataName)
    {
        var (topLevelTypeName, unmangledTopLevelTypeName) = GetTopLevelTypeNames(fullyQualifiedMetadataName);
        return topLevelTypeName is ['<', ..] || MightDeclareType(typeNames, topLevelTypeName, unmangledTopLevelTypeName);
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

    private static Cache GetCache(Compilation compilation) => Caches.GetValue(compilation, static compilation => new Cache(compilation));

    private static ReferenceCache GetReferenceCache(Compilation compilation)
    {
        var referencedAssemblies = compilation.SourceModule.ReferencedAssemblySymbols;
        var coreAssembly = compilation.ObjectType.ContainingAssembly;
        var includeCoreAssembly = coreAssembly is not null && !ReferenceEquals(coreAssembly, compilation.Assembly);

        // The compilations created from one another, using methods such as ReplaceSyntaxTree, share their array of references.
        // The references are bound again when the options change, so the cache is only shared when the assemblies are the same.
        if (ImmutableCollectionsMarshal.AsArray(compilation.ExternalReferences) is { } references && includeCoreAssembly)
        {
            var cache = ReferenceCaches.GetValue(references, _ => new ReferenceCache(referencedAssemblies, coreAssembly, includeCoreAssembly));
            if (cache.Matches(referencedAssemblies, coreAssembly))
                return cache;
        }

        return new ReferenceCache(referencedAssemblies, coreAssembly, includeCoreAssembly);
    }

    /// <summary>
    /// Caches the types declared by the references of a compilation, which do not depend on its source code:
    /// <list type="bullet">
    /// <item><description>The result of <see cref="Compilation.GetTypeByMetadataName(string)"/> when the compilation does not declare the top-level type, as it then only searches the references.</description></item>
    /// <item><description>The types of the references that <see cref="Compilation.GetTypesByMetadataName(string)"/> returns after the type of the compilation.</description></item>
    /// </list>
    /// The results depend on how the references are bound, and on the core library, so a cache is only used for the compilations whose referenced assemblies and core library are the same.
    /// </summary>
    private sealed class ReferenceCache
    {
        private readonly ImmutableArray<IAssemblySymbol> _referencedAssemblies;
        private readonly IAssemblySymbol? _coreAssembly;
        private readonly bool _includeCoreAssembly;
        private readonly Func<string, ImmutableArray<INamedTypeSymbol>> _getTypes;

        public ReferenceCache(ImmutableArray<IAssemblySymbol> referencedAssemblies, IAssemblySymbol? coreAssembly, bool includeCoreAssembly)
        {
            _referencedAssemblies = referencedAssemblies;
            _coreAssembly = coreAssembly;
            _includeCoreAssembly = includeCoreAssembly;
            _getTypes = GetTypesCore;
        }

        public ConcurrentDictionary<string, INamedTypeSymbol?> TypeFromReferences { get; } = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, ImmutableArray<INamedTypeSymbol>> TypesFromReferences { get; } = new(StringComparer.Ordinal);

        public ImmutableArray<INamedTypeSymbol> GetTypes(string fullyQualifiedMetadataName) => TypesFromReferences.GetOrAdd(fullyQualifiedMetadataName, _getTypes);

        public bool Matches(ImmutableArray<IAssemblySymbol> referencedAssemblies, IAssemblySymbol? coreAssembly)
        {
            if (!ReferenceEquals(coreAssembly, _coreAssembly) || referencedAssemblies.Length != _referencedAssemblies.Length)
                return false;

            for (var i = 0; i < referencedAssemblies.Length; i++)
            {
                if (!ReferenceEquals(referencedAssemblies[i], _referencedAssemblies[i]))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Same search as <see cref="Compilation.GetTypesByMetadataName(string)"/> after the compilation: the core library, then the other references.
        /// <see cref="IAssemblySymbol.GetTypeByMetadataName(string)"/> parses the name on every call, so the references that do not declare
        /// a type with the name of the top-level type are skipped, using <see cref="IAssemblySymbol.TypeNames"/>, which contains the names of
        /// the types they declare. The metadata names of the <see langword="file"/> types, which start with <c>&lt;</c>, are not in it.
        /// </summary>
        private ImmutableArray<INamedTypeSymbol> GetTypesCore(string fullyQualifiedMetadataName)
        {
            var (topLevelTypeName, unmangledTopLevelTypeName) = GetTopLevelTypeNames(fullyQualifiedMetadataName);
            var canSkipAssemblies = topLevelTypeName is not ['<', ..];

            var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            if (_includeCoreAssembly)
            {
                AddType(_coreAssembly!);
            }

            foreach (var assembly in _referencedAssemblies)
            {
                if (!ReferenceEquals(assembly, _coreAssembly))
                {
                    AddType(assembly);
                }
            }

            return builder.ToImmutable();

            void AddType(IAssemblySymbol assembly)
            {
                if (canSkipAssemblies && !MightDeclareType(assembly.TypeNames, topLevelTypeName, unmangledTopLevelTypeName))
                    return;

                if (assembly.GetTypeByMetadataName(fullyQualifiedMetadataName) is { } type)
                {
                    builder.Add(type);
                }
            }
        }
    }

    private sealed class Cache
    {
        private readonly Compilation _compilation;
        private readonly ReferenceCache _references;
        private readonly ICollection<string> _sourceTypeNames;
        private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _type = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, ImmutableArray<INamedTypeSymbol>> _types = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, INamedTypeSymbol?> _bestType = new(StringComparer.Ordinal);
        private readonly Func<string, INamedTypeSymbol?> _getTypeFromCompilation;
        private readonly Func<string, INamedTypeSymbol?> _getType;
        private readonly Func<string, ImmutableArray<INamedTypeSymbol>> _getTypes;
        private readonly Func<string, INamedTypeSymbol?> _getBestType;

        public Cache(Compilation compilation)
        {
            _compilation = compilation;
            _references = GetReferenceCache(compilation);
            _sourceTypeNames = compilation.Assembly.TypeNames;
            _getTypeFromCompilation = compilation.GetTypeByMetadataName;
            _getType = GetTypeCore;
            _getTypes = GetTypesCore;
            _getBestType = GetBestTypeCore;
        }

        public INamedTypeSymbol? GetType(string fullyQualifiedMetadataName) => _type.GetOrAdd(fullyQualifiedMetadataName, _getType);

        public ImmutableArray<INamedTypeSymbol> GetTypes(string fullyQualifiedMetadataName) => _types.GetOrAdd(fullyQualifiedMetadataName, _getTypes);

        public INamedTypeSymbol? GetBestType(string fullyQualifiedMetadataName) => _bestType.GetOrAdd(fullyQualifiedMetadataName, _getBestType);

        /// <summary>
        /// <see cref="Compilation.GetTypeByMetadataName(string)"/> returns the type of the compilation when it declares the top-level type,
        /// using the same search as <see cref="IAssemblySymbol.GetTypeByMetadataName(string)"/>, and only searches the references otherwise.
        /// The search of the compilation is skipped when it does not declare a type with the name of the top-level type, which is much
        /// faster than searching its namespaces on every new compilation, as most of the types the analyzers look up are not declared in it.
        /// </summary>
        private INamedTypeSymbol? GetTypeCore(string fullyQualifiedMetadataName)
        {
            var nestedTypeSeparatorIndex = fullyQualifiedMetadataName.IndexOf('+', StringComparison.Ordinal);
            var topLevelTypeName = nestedTypeSeparatorIndex >= 0 ? fullyQualifiedMetadataName[..nestedTypeSeparatorIndex] : fullyQualifiedMetadataName;
            if (MightDeclareType(_sourceTypeNames, fullyQualifiedMetadataName) && _compilation.Assembly.GetTypeByMetadataName(topLevelTypeName) is not null)
                return _compilation.GetTypeByMetadataName(fullyQualifiedMetadataName);

            return _references.TypeFromReferences.GetOrAdd(fullyQualifiedMetadataName, _getTypeFromCompilation);
        }

        /// <summary>Same search as <see cref="Compilation.GetTypesByMetadataName(string)"/>: the compilation, then the references.</summary>
        private ImmutableArray<INamedTypeSymbol> GetTypesCore(string fullyQualifiedMetadataName)
        {
            var typesFromReferences = _references.GetTypes(fullyQualifiedMetadataName);
            if (MightDeclareType(_sourceTypeNames, fullyQualifiedMetadataName) && _compilation.Assembly.GetTypeByMetadataName(fullyQualifiedMetadataName) is { } type)
                return typesFromReferences.Insert(0, type);

            return typesFromReferences;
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

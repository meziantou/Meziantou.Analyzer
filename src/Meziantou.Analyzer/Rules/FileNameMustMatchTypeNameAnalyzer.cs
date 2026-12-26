using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Meziantou.Analyzer.Configurations;

namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FileNameMustMatchTypeNameAnalyzer : DiagnosticAnalyzer
{
    private enum TypeNameMatchMode
    {
        Exact,
        Prefix,
        LongestCommonPrefix,
    }

    private enum TypesToMatch
    {
        All,
        First,
        Any,
    }

    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.FileNameMustMatchTypeName,
        title: "File name must match type name",
        messageFormat: "File name must match type name ({0} {1}), expected file name: {2}",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.FileNameMustMatchTypeName));

    private static readonly ConfigurationDefinition<string> ExcludedSymbolNamesConfiguration = new("dotnet_diagnostic." + Rule.Id + ".excluded_symbol_names", defaultValue: string.Empty);
    private static readonly ConfigurationDefinition<bool> ExcludeFileLocalTypesConfiguration = new(Rule.Id + ".exclude_file_local_types", defaultValue: true);
    private static readonly ConfigurationDefinition<bool> OnlyValidateFirstTypeConfiguration = new(Rule.Id + ".only_validate_first_type", defaultValue: false);
    private static readonly ConfigurationDefinition<string> TypesToMatchConfiguration = new(Rule.Id + ".types_to_match", defaultValue: string.Empty);
    private static readonly ConfigurationDefinition<bool> AllowOfTForAllGenericTypesConfiguration = new(Rule.Id + ".allow_oft_for_all_generic_types", defaultValue: false);
    private static readonly ConfigurationDefinition<string> ModeConfiguration = new(Rule.Id + ".mode", defaultValue: string.Empty);
    private static readonly ConfigurationDefinition<bool> AllowTypeNamePrefixConfiguration = new(Rule.Id + ".allow_type_name_prefix", defaultValue: false);
    private static readonly ConfigurationDefinition<bool> UseLongestTypeNamePrefixConfiguration = new(Rule.Id + ".use_longest_type_name_prefix", defaultValue: false);
    private static readonly ConfigurationDefinition<string> ExcludedFileNamePartsConfiguration = new(Rule.Id + ".excluded_file_name_parts", defaultValue: string.Empty);
    private static readonly ConfigurationDefinition<string> ExcludedFileNamePartsRegexConfiguration = new(Rule.Id + ".excluded_file_name_parts_regex", defaultValue: string.Empty) { RegexOptions = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterSymbolAction(AnalyzeSymbol, SymbolKind.NamedType);
    }

    private static void AnalyzeSymbol(SymbolAnalysisContext context)
    {
        var symbol = (INamedTypeSymbol)context.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.IsImplicitClass || symbol.Name.Contains('$', StringComparison.Ordinal))
            return;

        foreach (var location in symbol.Locations)
        {
            if (!location.IsInSource || string.IsNullOrEmpty(location.SourceTree?.FilePath))
                continue;

            // Nested type
            if (symbol.ContainingType is not null)
                continue;

            var typeNameMatchMode = GetTypeNameMatchMode(context, location.SourceTree);

            if (IsExcludedType(context, symbol, location.SourceTree))
                continue;

            var typesToMatch = GetTypesToMatch(context, location.SourceTree);
            if (typesToMatch is TypesToMatch.First)
            {
                var root = location.SourceTree.GetRoot(context.CancellationToken);
                var symbolNode = root.FindNode(location.SourceSpan);

                var isFirstType = true;
                foreach (var node in root.DescendantNodesAndSelf(descendIntoChildren: static node => !IsTypeDeclaration(node)))
                {
                    if (!IsTypeDeclaration(node))
                        continue;

                    if (node.SpanStart < symbolNode.SpanStart)
                    {
                        isFirstType = false;
                        break;
                    }
                }

                if (!isFirstType)
                    continue;
            }

            if (IsMatchingFileName(context, symbol, location.SourceTree, typeNameMatchMode))
                continue;

            if (typesToMatch is TypesToMatch.Any && !IsFirstTypeOfFileWithoutMatchingType(context, location, typeNameMatchMode))
                continue;

            context.ReportDiagnostic(Rule, location, GetTypeKindDisplayString(symbol), symbol.Name, GetExpectedFileName(context, symbol, location.SourceTree, typeNameMatchMode));
        }
    }

    private static bool IsExcludedType(SymbolAnalysisContext context, INamedTypeSymbol symbol, SyntaxTree sourceTree)
    {
        // MA0048.exclude_file_local_types
        if (symbol.IsFileLocal && context.Options.GetConfigurationValue(sourceTree, ExcludeFileLocalTypesConfiguration))
            return true;

        // dotnet_diagnostic.MA0048.excluded_symbol_names
        var excludedSymbolNames = context.Options.GetConfigurationValue(sourceTree, ExcludedSymbolNamesConfiguration);
        if (string.IsNullOrEmpty(excludedSymbolNames))
            return false;

        var symbolDeclarationId = DocumentationCommentId.CreateDeclarationId(symbol);
        foreach (var excludedSymbolName in excludedSymbolNames.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsWildcardMatch(symbol.Name, excludedSymbolName) || (symbolDeclarationId is not null && IsWildcardMatch(symbolDeclarationId, excludedSymbolName)))
                return true;
        }

        return false;
    }

    // The excluded types are ignored: they are neither the first type of the file, nor a type matching the file name
    private static bool IsFirstTypeOfFileWithoutMatchingType(SymbolAnalysisContext context, Location typeLocation, TypeNameMatchMode typeNameMatchMode)
    {
        var sourceTree = typeLocation.SourceTree!;
        var root = sourceTree.GetRoot(context.CancellationToken);

        // The top-level statements declare the entry point type, even when the file does not contain an explicit declaration of it
        if (root is CompilationUnitSyntax compilationUnit && compilationUnit.Members.Any(SyntaxKind.GlobalStatement))
        {
            foreach (var type in context.Compilation.Assembly.GlobalNamespace.GetTypeMembers(WellKnownMemberNames.TopLevelStatementsEntryPointTypeName))
            {
                if (type.IsTopLevelStatementsEntryPointType() && !IsExcludedType(context, type, sourceTree) && IsMatchingFileName(context, type, sourceTree, typeNameMatchMode))
                    return false;
            }
        }

        var isFirstType = true;
        foreach (var node in root.DescendantNodesAndSelf(descendIntoChildren: static node => !IsTypeDeclaration(node)))
        {
            if (!TryGetTypeDeclarationName(node, out var typeName))
                continue;

            var symbol = GetTopLevelTypeSymbol(context.Compilation, node, typeName);
            if (symbol is null || IsExcludedType(context, symbol, sourceTree))
                continue;

            if (isFirstType && !node.Span.Contains(typeLocation.SourceSpan))
                return false;

            isFirstType = false;
            if (IsMatchingFileName(context, symbol, sourceTree, typeNameMatchMode))
                return false;
        }

        return true;
    }

    // A symbol action does not provide a semantic model, so the symbol is found from its containing namespace
    private static INamedTypeSymbol? GetTopLevelTypeSymbol(Compilation compilation, SyntaxNode typeDeclaration, string typeName)
    {
        var containingNamespace = GetNamespaceSymbol(compilation, typeDeclaration.Parent);
        if (containingNamespace is null)
            return null;

        foreach (var type in containingNamespace.GetTypeMembers(typeName))
        {
            foreach (var location in type.Locations)
            {
                if (location.SourceTree == typeDeclaration.SyntaxTree && typeDeclaration.Span.Contains(location.SourceSpan))
                    return type;
            }
        }

        return null;
    }

    private static INamespaceSymbol? GetNamespaceSymbol(Compilation compilation, SyntaxNode? node)
    {
        var namespaceDeclaration = node?.FirstAncestorOrSelf<BaseNamespaceDeclarationSyntax>();
        if (namespaceDeclaration is null)
            return compilation.Assembly.GlobalNamespace;

        return GetNamespaceSymbol(GetNamespaceSymbol(compilation, namespaceDeclaration.Parent), namespaceDeclaration.Name);
    }

    private static INamespaceSymbol? GetNamespaceSymbol(INamespaceSymbol? parent, NameSyntax name)
    {
        if (name is QualifiedNameSyntax qualifiedName)
            return GetNamespaceSymbol(GetNamespaceSymbol(parent, qualifiedName.Left), qualifiedName.Right);

        if (parent is null || name is not SimpleNameSyntax simpleName)
            return null;

        foreach (var member in parent.GetNamespaceMembers())
        {
            if (member.Name == simpleName.Identifier.ValueText)
                return member;
        }

        return null;
    }

    private static bool IsMatchingFileName(SymbolAnalysisContext context, INamedTypeSymbol symbol, SyntaxTree sourceTree, TypeNameMatchMode typeNameMatchMode)
    {
        var filePath = sourceTree.FilePath;
        if (IsMatchingFileName(context, symbol, sourceTree, GetFileName(filePath.AsSpan()), typeNameMatchMode))
            return true;

        // MA0048.excluded_file_name_parts
        var fileNameWithoutExcludedParts = GetFileNameWithoutExcludedParts(context, sourceTree, filePath.AsSpan());
        return fileNameWithoutExcludedParts is not null && IsMatchingFileName(context, symbol, sourceTree, fileNameWithoutExcludedParts.AsSpan(), typeNameMatchMode);
    }

    private static bool IsMatchingFileName(SymbolAnalysisContext context, INamedTypeSymbol symbol, SyntaxTree sourceTree, ReadOnlySpan<char> fileName, TypeNameMatchMode typeNameMatchMode)
    {
        var symbolName = symbol.Name;

        if (fileName.Equals(symbolName.AsSpan(), StringComparison.OrdinalIgnoreCase))
            return true;

        if (!fileName.IsEmpty && symbolName.AsSpan().StartsWith(fileName, StringComparison.OrdinalIgnoreCase) &&
            (typeNameMatchMode is TypeNameMatchMode.Prefix ||
            (typeNameMatchMode is TypeNameMatchMode.LongestCommonPrefix && IsLongestTypeNamePrefix(context, sourceTree, fileName))))
            return true;

        if (symbol.Arity > 0)
        {
            // Type`1
            if (fileName.Equals((symbolName + "`" + symbol.Arity.ToString(CultureInfo.InvariantCulture)).AsSpan(), StringComparison.OrdinalIgnoreCase))
                return true;

            // Type{T}
            if (fileName.Equals((symbolName + '{' + string.Join(',', symbol.TypeParameters.Select(t => t.Name)) + '}').AsSpan(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (symbol.Arity == 1 || (symbol.Arity > 1 && context.Options.GetConfigurationValue(sourceTree, AllowOfTForAllGenericTypesConfiguration)))
        {
            // TypeOfT
            if (fileName.Equals((symbolName + "OfT").AsSpan(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static ReadOnlySpan<char> RemoveDirectory(ReadOnlySpan<char> filePath)
    {
        var fileNameIndex = filePath.LastIndexOfAny('/', '\\');
        if (fileNameIndex >= 0)
            return filePath[(fileNameIndex + 1)..];

        return filePath;
    }

    private static ReadOnlySpan<char> GetFileName(ReadOnlySpan<char> filePath)
    {
        var fileName = RemoveDirectory(filePath);

        var index = fileName.IndexOf('.');
        if (index < 0)
            return fileName;

        return fileName[..index];
    }

    private static ReadOnlySpan<char> GetFileNameWithoutExtension(ReadOnlySpan<char> filePath)
    {
        var fileName = RemoveDirectory(filePath);

        var index = fileName.LastIndexOf('.');
        if (index < 0)
            return fileName;

        return fileName[..index];
    }

    private static string? GetFileNameWithoutExcludedParts(SymbolAnalysisContext context, SyntaxTree sourceTree, ReadOnlySpan<char> filePath)
    {
        var excludedParts = context.Options.GetConfigurationValue(sourceTree, ExcludedFileNamePartsConfiguration);
        context.Options.TryGetConfigurationRegex(sourceTree, ExcludedFileNamePartsRegexConfiguration, out var excludedPartsRegex);
        if (string.IsNullOrEmpty(excludedParts) && excludedPartsRegex is null)
            return null;

        var fileName = GetFileNameWithoutExtension(filePath).ToString();

        // The regex is applied first, so it can match the dots that MA0048.excluded_file_name_parts may remove
        if (excludedPartsRegex is not null)
        {
            fileName = RegexCache.Replace(excludedPartsRegex, fileName, replacement: "", defaultValue: fileName);
        }

        foreach (var part in excludedParts.Split([',', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            var excludedPart = part.Trim();
            if (excludedPart.Length is 0)
                continue;

            fileName = fileName.Replace(excludedPart, "", StringComparison.OrdinalIgnoreCase);
        }

        return fileName.Length is 0 ? null : fileName;
    }

    private static TypeNameMatchMode GetTypeNameMatchMode(SymbolAnalysisContext context, SyntaxTree sourceTree)
    {
        var mode = context.Options.GetConfigurationValue(sourceTree, ModeConfiguration);
        if (mode.Equals(nameof(TypeNameMatchMode.Exact), StringComparison.OrdinalIgnoreCase))
            return TypeNameMatchMode.Exact;

        if (mode.Equals(nameof(TypeNameMatchMode.Prefix), StringComparison.OrdinalIgnoreCase))
            return TypeNameMatchMode.Prefix;

        if (mode.Equals(nameof(TypeNameMatchMode.LongestCommonPrefix), StringComparison.OrdinalIgnoreCase))
            return TypeNameMatchMode.LongestCommonPrefix;

        // Backward compatibility
        if (!context.Options.GetConfigurationValue(sourceTree, AllowTypeNamePrefixConfiguration))
            return TypeNameMatchMode.Exact;

        return context.Options.GetConfigurationValue(sourceTree, UseLongestTypeNamePrefixConfiguration)
            ? TypeNameMatchMode.LongestCommonPrefix
            : TypeNameMatchMode.Prefix;
    }

    private static TypesToMatch GetTypesToMatch(SymbolAnalysisContext context, SyntaxTree sourceTree)
    {
        var typesToMatch = context.Options.GetConfigurationValue(sourceTree, TypesToMatchConfiguration);
        if (typesToMatch.Equals(nameof(TypesToMatch.All), StringComparison.OrdinalIgnoreCase))
            return TypesToMatch.All;

        if (typesToMatch.Equals(nameof(TypesToMatch.First), StringComparison.OrdinalIgnoreCase))
            return TypesToMatch.First;

        if (typesToMatch.Equals(nameof(TypesToMatch.Any), StringComparison.OrdinalIgnoreCase))
            return TypesToMatch.Any;

        // Backward compatibility
        return context.Options.GetConfigurationValue(sourceTree, OnlyValidateFirstTypeConfiguration)
            ? TypesToMatch.First
            : TypesToMatch.All;
    }

    private static string GetExpectedFileName(SymbolAnalysisContext context, INamedTypeSymbol symbol, SyntaxTree sourceTree, TypeNameMatchMode typeNameMatchMode)
    {
        return typeNameMatchMode switch
        {
            TypeNameMatchMode.Exact => "'" + symbol.Name + "'",
            TypeNameMatchMode.Prefix => "a prefix of '" + symbol.Name + "'",
            TypeNameMatchMode.LongestCommonPrefix => GetExpectedLongestCommonPrefixFileName(context, sourceTree, symbol.Name),
            _ => throw new ArgumentOutOfRangeException(nameof(typeNameMatchMode)),
        };
    }

    private static string GetExpectedLongestCommonPrefixFileName(SymbolAnalysisContext context, SyntaxTree sourceTree, string fallbackTypeName)
    {
        var typeNames = GetTopLevelTypeNames(context, sourceTree);
        var longestCommonPrefixLength = GetLongestCommonPrefixLength(typeNames);
        if (longestCommonPrefixLength <= 0)
            return "'" + fallbackTypeName + "'";

        return "'" + typeNames![0].AsSpan(0, longestCommonPrefixLength).ToString() + "'";
    }

    private static bool IsLongestTypeNamePrefix(SymbolAnalysisContext context, SyntaxTree sourceTree, ReadOnlySpan<char> fileName)
    {
        var typeNames = GetTopLevelTypeNames(context, sourceTree);

        // The types that do not start with the file name are not required to match, so they must not shorten the common prefix
        if (typeNames is not null && GetTypesToMatch(context, sourceTree) is TypesToMatch.Any)
        {
            for (var i = typeNames.Count - 1; i >= 0; i--)
            {
                if (!typeNames[i].AsSpan().StartsWith(fileName, StringComparison.OrdinalIgnoreCase))
                {
                    typeNames.RemoveAt(i);
                }
            }
        }

        var longestCommonPrefixLength = GetLongestCommonPrefixLength(typeNames);
        if (longestCommonPrefixLength < 0)
            return true;

        if (longestCommonPrefixLength == 0)
            return false;

        return longestCommonPrefixLength == fileName.Length &&
               typeNames![0].AsSpan(0, longestCommonPrefixLength).Equals(fileName, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string>? GetTopLevelTypeNames(SymbolAnalysisContext context, SyntaxTree sourceTree)
    {
        var root = sourceTree.GetRoot(context.CancellationToken);
        List<string>? typeNames = null;

        var excludeFileLocalTypes = context.Options.GetConfigurationValue(sourceTree, ExcludeFileLocalTypesConfiguration);

        foreach (var node in root.DescendantNodesAndSelf(descendIntoChildren: static node => !IsTypeDeclaration(node)))
        {
            if (!TryGetTypeDeclarationName(node, out var typeName))
                continue;

            if (excludeFileLocalTypes && IsFileLocalType(node))
                continue;

            typeNames ??= new List<string>();
            typeNames.Add(typeName);
        }

        return typeNames;
    }

    // -1: no/one type, 0: no common prefix, >0: prefix length
    private static int GetLongestCommonPrefixLength(List<string>? typeNames)
    {
        if (typeNames is null || typeNames.Count <= 1)
            return -1;

        var commonPrefixLength = typeNames[0].Length;
        for (var i = 1; i < typeNames.Count; i++)
        {
            commonPrefixLength = GetCommonPrefixLength(typeNames[0], typeNames[i], commonPrefixLength);
            if (commonPrefixLength == 0)
                return 0;
        }

        return commonPrefixLength;
    }

    private static int GetCommonPrefixLength(string left, string right, int maxLength)
    {
        var length = Math.Min(maxLength, right.Length);
        var index = 0;
        while (index < length && char.ToUpperInvariant(left[index]) == char.ToUpperInvariant(right[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsTypeDeclaration(SyntaxNode node)
    {
        return node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;
    }

    private static bool TryGetTypeDeclarationName(SyntaxNode node, [NotNullWhen(true)] out string? typeName)
    {
        switch (node)
        {
            case BaseTypeDeclarationSyntax typeDeclaration:
                typeName = typeDeclaration.Identifier.ValueText;
                return true;
            case DelegateDeclarationSyntax delegateDeclaration:
                typeName = delegateDeclaration.Identifier.ValueText;
                return true;
            default:
                typeName = null;
                return false;
        }
    }

    private static bool IsFileLocalType(SyntaxNode node)
    {
        return node switch
        {
            BaseTypeDeclarationSyntax typeDeclaration => typeDeclaration.Modifiers.Any(SyntaxKind.FileKeyword),
            DelegateDeclarationSyntax delegateDeclaration => delegateDeclaration.Modifiers.Any(SyntaxKind.FileKeyword),
            _ => false,
        };
    }

    /// <summary>
    /// Implemented wildcard pattern match
    /// </summary>
    /// <example>
    /// Would match FooManager for expression *Manager
    /// </example>
    private static bool IsWildcardMatch(string input, string pattern)
    {
        var wildcardPattern = $"^{Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal)}$";
        return Regex.IsMatch(input, wildcardPattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    }

    private static string GetTypeKindDisplayString(INamedTypeSymbol symbol)
    {
        return symbol.TypeKind switch
        {
            TypeKind.Class when symbol.IsRecord => "record",
            TypeKind.Class => "class",
            TypeKind.Struct when symbol.IsRecord => "record struct",
            TypeKind.Struct => "struct",
            TypeKind.Interface => "interface",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
#pragma warning disable CA1308 // Normalize strings to uppercase
            _ => symbol.TypeKind.ToString().ToLowerInvariant(),
#pragma warning restore CA1308 // Normalize strings to uppercase
        };
    }
}

namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TypeCannotBeUsedInAnAttributeParameterAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.TypeCannotBeUsedInAnAttributeParameter,
        title: "Type cannot be used as an attribute argument",
        messageFormat: "Type cannot be used as an attribute argument",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: false,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.TypeCannotBeUsedInAnAttributeParameter));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(context =>
        {
            var analyzerContext = new AnalyzerContext(context.Compilation);
            if (!analyzerContext.IsValid)
                return;

            context.RegisterSymbolAction(context =>
            {
                var method = (IMethodSymbol)context.Symbol;
                if (method.MethodKind is MethodKind.Constructor && method.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal && analyzerContext.IsAttribute(method))
                {
                    foreach (var parameter in method.Parameters)
                    {
                        if (!analyzerContext.IsTypeValid(parameter.Type))
                        {
                            context.ReportDiagnostic(Rule, parameter);
                        }
                    }
                }
            }, SymbolKind.Method);

            context.RegisterSymbolAction(context =>
            {
                var field = (IFieldSymbol)context.Symbol;
                if (field.DeclaredAccessibility is Accessibility.Public && !field.IsStatic && !field.IsReadOnly && !field.IsConst && analyzerContext.IsAttribute(field))
                {
                    if (!analyzerContext.IsTypeValid(field.Type))
                    {
                        context.ReportDiagnostic(Rule, field);
                    }
                }
            }, SymbolKind.Field);

            context.RegisterSymbolAction(context =>
            {
                var property = (IPropertySymbol)context.Symbol;
                // Only the public, non-static, and non-indexer properties with a public setter (set or init) can be used as named arguments
                if (property.DeclaredAccessibility is Accessibility.Public && property.SetMethod is { DeclaredAccessibility: Accessibility.Public } && !property.IsStatic && !property.IsIndexer && analyzerContext.IsAttribute(property))
                {
                    if (!analyzerContext.IsTypeValid(property.Type))
                    {
                        context.ReportDiagnostic(Rule, property);
                    }
                }
            }, SymbolKind.Property);
        });
    }

    private sealed class AnalyzerContext(Compilation compilation)
    {
        private readonly ITypeSymbol? _attributeSymbol = compilation.GetCachedTypeByMetadataName("System.Attribute");
        private readonly ITypeSymbol? _typeSymbol = compilation.GetCachedTypeByMetadataName("System.Type");

        public bool IsValid => _attributeSymbol is not null;

        public bool IsAttribute(ISymbol methodSymbol)
        {
            return methodSymbol.ContainingType.IsOrInheritsFrom(_attributeSymbol);
        }

        public bool IsTypeValid(ITypeSymbol type)
        {
            return IsTypeValid(type, allowArray: true);

            bool IsTypeValid(ITypeSymbol type, bool allowArray)
            {
                switch (type.SpecialType)
                {
                    case SpecialType.System_Boolean:
                    case SpecialType.System_Char:
                    case SpecialType.System_Byte:
                    case SpecialType.System_SByte:
                    case SpecialType.System_Int16:
                    case SpecialType.System_Int32:
                    case SpecialType.System_Int64:
                    case SpecialType.System_String:
                    case SpecialType.System_UInt32:
                    case SpecialType.System_UInt64:
                    case SpecialType.System_UInt16:
                    case SpecialType.System_Single:
                    case SpecialType.System_Double:
                    case SpecialType.System_Object:
                        return true;
                }

                if (type.IsEqualTo(_typeSymbol))
                    return true;

                // System.Enum itself is not an enum type, so it is not a valid attribute parameter type
                if (type.TypeKind is TypeKind.Enum)
                    return true;

                if (allowArray && type is IArrayTypeSymbol array && array.Rank is 1 && IsTypeValid(array.ElementType, allowArray: false))
                    return true;

                return false;
            }
        }
    }
}
namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UsePartialPropertyInsteadOfPartialMethodForGeneratedRegexAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.UsePartialPropertyInsteadOfPartialMethodForGeneratedRegex,
        title: "Use partial property instead of partial method for GeneratedRegex",
        messageFormat: "Use partial property instead of partial method for GeneratedRegex",
        RuleCategories.Design,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.UsePartialPropertyInsteadOfPartialMethodForGeneratedRegex),
        customTags: [GeneratedCodeReporting.ReportInGeneratedCodeTag]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);

        context.RegisterCompilationStartAction(ctx =>
        {
            var generatedRegexAttributeSymbol = ctx.Compilation.GetCachedTypeByMetadataName("System.Text.RegularExpressions.GeneratedRegexAttribute");
            if (generatedRegexAttributeSymbol is null || !UseRegexSourceGeneratorAnalyzerCommon.CanBeAppliedToProperties(ctx.Compilation, generatedRegexAttributeSymbol))
                return;

            var regexSymbol = ctx.Compilation.GetCachedTypeByMetadataName("System.Text.RegularExpressions.Regex");
            if (regexSymbol is null)
                return;

            ctx.RegisterSymbolAction(symbolCtx => AnalyzeMethod(symbolCtx, generatedRegexAttributeSymbol, regexSymbol), SymbolKind.Method);
        });
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, INamedTypeSymbol generatedRegexAttributeSymbol, INamedTypeSymbol regexSymbol)
    {
        var method = (IMethodSymbol)context.Symbol;

        // Check language version from the symbol's actual syntax tree
        var syntaxTree = method.Locations.FirstOrDefault()?.SourceTree;
        if (syntaxTree is null || !syntaxTree.GetCSharpLanguageVersion().IsCSharp13OrGreater())
            return;

        // Must be a partial definition (not the implementation)
        if (!method.IsPartialDefinition)
            return;

        // Must have no parameters
        if (method.Parameters.Length > 0)
            return;

        // Must return Regex
        if (!method.ReturnType.IsEqualTo(regexSymbol))
            return;

        // Must have GeneratedRegex attribute
        if (method.HasAttribute(generatedRegexAttributeSymbol))
        {
            context.ReportDiagnostic(Rule, method);
        }
    }
}

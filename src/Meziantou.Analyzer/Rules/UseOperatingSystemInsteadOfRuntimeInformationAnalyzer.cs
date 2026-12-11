namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseOperatingSystemInsteadOfRuntimeInformationAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.UseOperatingSystemInsteadOfRuntimeInformation,
        title: "Use System.OperatingSystem to check the current OS",
        messageFormat: "Use System.OperatingSystem to check the current OS",
        RuleCategories.Performance,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.UseOperatingSystemInsteadOfRuntimeInformation),
        customTags: [GeneratedCodeReporting.ReportInGeneratedCodeTag]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(context =>
        {
            // RuntimeInformation.IsOSPlatform(OSPlatform) and OperatingSystem.IsWindows()
            var osPlatformSymbol = context.Compilation.GetCachedTypeByMetadataName("System.Runtime.InteropServices.OSPlatform");
            var isOSPlatformSymbol = context.Compilation.GetCachedTypeByMetadataName("System.Runtime.InteropServices.RuntimeInformation")?.GetMembers("IsOSPlatform")
                .FirstOrDefault(member => member is IMethodSymbol { Parameters: [{ Type: var parameterType }] } && parameterType.IsEqualTo(osPlatformSymbol));
            var operatingSystemSymbol = context.Compilation.GetCachedTypeByMetadataName("System.OperatingSystem")?.GetMembers("IsWindows")
                .FirstOrDefault(member => member is IMethodSymbol { Parameters.IsEmpty: true });
            if (isOSPlatformSymbol is null || operatingSystemSymbol is null || !context.Compilation.IsSymbolAccessibleWithin(operatingSystemSymbol, context.Compilation.Assembly) || osPlatformSymbol is null)
                return;

            context.RegisterOperationAction(context => AnalyzeInvocation(context, isOSPlatformSymbol, osPlatformSymbol), OperationKind.Invocation);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, ISymbol runtimeInformationSymbol, INamedTypeSymbol osPlatformSymbol)
    {
        var operation = (IInvocationOperation)context.Operation;
        if (operation.Arguments.Length == 1 && SymbolEqualityComparer.Default.Equals(runtimeInformationSymbol, operation.TargetMethod))
        {
            if (operation.Arguments[0].Value is IMemberReferenceOperation access)
            {
                if (access.Member.ContainingType.IsEqualTo(osPlatformSymbol))
                {
                    context.ReportDiagnostic(Rule, operation);
                }
            }
        }
    }
}

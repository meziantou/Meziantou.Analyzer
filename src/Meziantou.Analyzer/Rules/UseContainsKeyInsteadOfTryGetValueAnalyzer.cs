namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseContainsKeyInsteadOfTryGetValueAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.UseContainsKeyInsteadOfTryGetValue,
        title: "Use ContainsKey instead of TryGetValue",
        messageFormat: "Use ContainsKey instead of TryGetValue",
        RuleCategories.Performance,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.UseContainsKeyInsteadOfTryGetValue));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(ctx =>
        {
            var analyzerContext = new AnalyzerContext(ctx.Compilation);
            ctx.RegisterOperationAction(analyzerContext.AnalyzeInvocation, OperationKind.Invocation);
        });
    }

    private sealed class AnalyzerContext(Compilation compilation)
    {
        private INamedTypeSymbol? IReadOnlyDictionary { get; } = compilation.GetCachedTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2");
        private INamedTypeSymbol? IDictionary { get; } = compilation.GetCachedTypeByMetadataName("System.Collections.Generic.IDictionary`2");

        public void AnalyzeInvocation(OperationAnalysisContext context)
        {
            var operation = (IInvocationOperation)context.Operation;

            if (operation is { TargetMethod: { Name: "TryGetValue", Parameters.Length: 2, ContainingType: not null }, Arguments: [_, { Value: IDiscardOperation }] })
            {
                foreach (var symbol in (ReadOnlySpan<INamedTypeSymbol?>)[IReadOnlyDictionary, IDictionary])
                {
                    if (symbol is not null)
                    {
                        var iface = operation.TargetMethod.ContainingType.OriginalDefinition.IsEqualTo(symbol) ? operation.TargetMethod.ContainingType : operation.TargetMethod.ContainingType.AllInterfaces.FirstOrDefault(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, symbol));
                        if (iface is not null)
                        {
                            if (iface.GetMembers("TryGetValue").FirstOrDefault() is IMethodSymbol member)
                            {
                                var implementation = operation.TargetMethod.IsEqualTo(member) ? member : operation.TargetMethod.ContainingType.FindImplementationForInterfaceMember(member);
                                if (SymbolEqualityComparer.Default.Equals(operation.TargetMethod, implementation) && !IsContainsKeyExplicitlyImplemented(operation.Instance?.Type, iface))
                                {
                                    context.ReportDiagnostic(Rule, operation);
                                    return;
                                }
                            }
                        }
                    }
                }
            }
        }

        // A member implemented explicitly is not meant to be called on the type
        private static bool IsContainsKeyExplicitlyImplemented(ITypeSymbol? instanceType, INamedTypeSymbol iface)
        {
            if (instanceType is null || iface.GetMembers("ContainsKey").FirstOrDefault() is not IMethodSymbol containsKey)
                return false;

            return instanceType.FindImplementationForInterfaceMember(containsKey) is IMethodSymbol { MethodKind: MethodKind.ExplicitInterfaceImplementation };
        }
    }
}
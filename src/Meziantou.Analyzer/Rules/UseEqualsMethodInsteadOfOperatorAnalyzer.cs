namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseEqualsMethodInsteadOfOperatorAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.UseEqualsMethodInsteadOfOperator,
        title: "Use Equals method instead of operator",
        messageFormat: "Use Equals method instead of == or != operator",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.UseEqualsMethodInsteadOfOperator));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(context =>
        {
            if (context.Compilation.GetSpecialType(SpecialType.System_Object).GetMembers("Equals").FirstOrDefault() is not IMethodSymbol objectEqualsSymbol)
                return;

            var cultureInfoSymbol = context.Compilation.GetCachedTypeByMetadataName("System.Globalization.CultureInfo");
            if (cultureInfoSymbol is null)
                return;

            context.RegisterOperationAction(context => AnalyzerBinaryOperation(context, objectEqualsSymbol, cultureInfoSymbol), OperationKind.Binary);
        });
    }

    private static void AnalyzerBinaryOperation(OperationAnalysisContext context, IMethodSymbol objectEqualsSymbol, ITypeSymbol cultureInfoSymbol)
    {
        var operation = (IBinaryOperation)context.Operation;
        if (operation is { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals, OperatorMethod: null })
        {
            if (IsNull(operation.LeftOperand) || IsNull(operation.RightOperand))
                return;

            // Comparing with "this" is an intentional reference comparison, such as the shortcut of an Equals method.
            // Using Equals instead would call the Equals method of the current instance, which recurses infinitely in Equals.
            if (IsThis(operation.LeftOperand) || IsThis(operation.RightOperand))
                return;

            var leftType = operation.LeftOperand.UnwrapImplicitConversions().Type;
            if (operation.IsLifted)
            {
                leftType = leftType.GetUnderlyingNullableTypeOrSelf();
            }

            if (leftType is null)
                return;

            if (leftType.IsValueType)
                return;

            switch (leftType.SpecialType)
            {
                case SpecialType.System_Enum:
                case SpecialType.System_Object:
                case SpecialType.System_String:
                    return;
            }

            // Most usages of CultureInfo are safe to ignore as instance of CultureInfo are cached. Reference equality is usually ok.
            if (leftType.IsEqualTo(cultureInfoSymbol))
                return;

            var overrideEqualsSymbol = leftType.GetMembers("Equals").OfType<IMethodSymbol>().FirstOrDefault(m => m.IsOrOverrides(objectEqualsSymbol));
            if (overrideEqualsSymbol is not null)
            {
                context.ReportDiagnostic(Rule, operation);
            }
        }
    }

    public static bool IsNull(IOperation operation)
        => operation.UnwrapConversions() is ILiteralOperation { ConstantValue: { HasValue: true, Value: null } };

    private static bool IsThis(IOperation operation)
        => operation.UnwrapConversions() is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };
}

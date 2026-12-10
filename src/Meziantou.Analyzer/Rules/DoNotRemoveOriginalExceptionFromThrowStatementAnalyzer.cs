using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DoNotRemoveOriginalExceptionFromThrowStatementAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.DoNotRemoveOriginalExceptionFromThrowStatement,
        title: "Prefer rethrowing an exception implicitly",
        messageFormat: "Prefer rethrowing an exception implicitly",
        RuleCategories.Usage,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.DoNotRemoveOriginalExceptionFromThrowStatement));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterOperationAction(Analyze, OperationKind.Throw);
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var operation = (IThrowOperation)context.Operation;
        if (operation.Exception is null)
            return;

        // A throw expression cannot be replaced by a bare throw
        if (operation.Syntax is not ThrowStatementSyntax)
            return;

        if (operation.Exception.UnwrapImplicitConversions() is not ILocalReferenceOperation localReferenceOperation)
            return;

        var catchOperation = GetEnclosingCatchClause(operation);
        if (catchOperation is null)
            return;

        if (!catchOperation.Locals.Contains(localReferenceOperation.Local))
            return;

        // A bare throw rethrows the original exception, not the value assigned to the local
        if (IsWrittenTo(catchOperation, localReferenceOperation.Local))
            return;

        context.ReportDiagnostic(Rule, operation);
    }

    private static ICatchClauseOperation? GetEnclosingCatchClause(IOperation operation)
    {
        var previous = operation;
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            switch (parent)
            {
                case ICatchClauseOperation catchClause:
                    return catchClause;

                // A bare throw is not allowed in an anonymous function, a local function (CS0156), or a finally block (CS0724)
                case IAnonymousFunctionOperation or ILocalFunctionOperation:
                case ITryOperation tryOperation when tryOperation.Finally == previous:
                    return null;
            }

            previous = parent;
        }

        return null;
    }

    private static bool IsWrittenTo(ICatchClauseOperation catchOperation, ILocalSymbol local)
    {
        foreach (var descendant in catchOperation.Descendants())
        {
            if (descendant is ILocalReferenceOperation localReference && SymbolEqualityComparer.Default.Equals(localReference.Local, local) && IsWrite(localReference))
                return true;
        }

        return false;
    }

    private static bool IsWrite(IOperation operation)
    {
        while (operation.Parent is ITupleOperation tuple)
        {
            operation = tuple;
        }

        return operation.Parent switch
        {
            ISimpleAssignmentOperation { IsRef: true } => true,
            IAssignmentOperation assignment => assignment.Target == operation,
            IIncrementOrDecrementOperation => true,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => true,
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: RefKind.Ref } } => true,
            _ => false,
        };
    }
}

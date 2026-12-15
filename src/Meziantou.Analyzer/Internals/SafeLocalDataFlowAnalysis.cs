// The methods have the same signatures as the ones of Meziantou.Framework.Roslyn.LocalDataFlowAnalysis. This file must use the
// "Meziantou.Analyzer" namespace: the extension methods of an enclosing namespace win over the ones of the global using directives,
// so the rules cannot use the methods of the package by mistake.
namespace Meziantou.Analyzer;

/// <summary>
/// Wraps <see cref="LocalDataFlowAnalysis"/> to ignore the exceptions thrown by Roslyn. The analysis gets the operation of all the
/// assignments that precede the local, and Roslyn throws for some invalid ones, such as the attribute <c>[A($$ = 0)]</c>.
/// In this case, the data flow analysis is not used.
/// </summary>
internal static class SafeLocalDataFlowAnalysis
{
    public static ITypeSymbol? GetActualType(this IOperation operation, CancellationToken cancellationToken)
    {
        return operation.GetActualType(useDataFlowAnalysis: true, cancellationToken);
    }

    public static ITypeSymbol? GetActualType(this IOperation operation, bool useDataFlowAnalysis, CancellationToken cancellationToken)
    {
        try
        {
            return LocalDataFlowAnalysis.GetActualType(operation, useDataFlowAnalysis, cancellationToken);
        }
        catch (InvalidOperationException) when (useDataFlowAnalysis)
        {
            return LocalDataFlowAnalysis.GetActualType(operation, useDataFlowAnalysis: false, cancellationToken);
        }
    }

    public static bool TryGetConstantValue(this IOperation operation, out object? value, CancellationToken cancellationToken)
    {
        return operation.TryGetConstantValue(useDataFlowAnalysis: true, out value, cancellationToken);
    }

    public static bool TryGetConstantValue(this IOperation operation, bool useDataFlowAnalysis, out object? value, CancellationToken cancellationToken)
    {
        try
        {
            return LocalDataFlowAnalysis.TryGetConstantValue(operation, useDataFlowAnalysis, out value, cancellationToken);
        }
        catch (InvalidOperationException) when (useDataFlowAnalysis)
        {
            return LocalDataFlowAnalysis.TryGetConstantValue(operation, useDataFlowAnalysis: false, out value, cancellationToken);
        }
    }
}

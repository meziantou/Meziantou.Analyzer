namespace Meziantou.Analyzer.Internals;

internal static class NumericHelpers
{
    /// <summary>
    /// Indicates whether the value of the operation is known to be 0, including when it comes from a local. The data flow analysis stops at the
    /// conversions that create another value, such as the one from <see langword="int"/> to <see langword="double"/>, but these conversions preserve 0.
    /// </summary>
    public static bool IsKnownZero(this IOperation operation, CancellationToken cancellationToken)
    {
        while (operation is IConversionOperation { IsImplicit: true, Conversion.IsNumeric: true, ConstantValue.HasValue: false } conversion)
        {
            operation = conversion.Operand;
        }

        return operation.TryGetConstantValue(out var value, cancellationToken) && IsZero(value);
    }

    public static bool IsZero(object? value)
    {
        return value switch
        {
            int i => i == 0,
            long l => l == 0,
            double d => d == 0.0,
            float f => f == 0.0f,
            decimal dec => dec == 0m,
            byte b => b == 0,
            sbyte sb => sb == 0,
            short s => s == 0,
            ushort us => us == 0,
            uint ui => ui == 0,
            ulong ul => ul == 0,
            _ => false,
        };
    }

    public static bool IsSingleBitSet(object? value)
    {
        return value switch
        {
            null => false,
            sbyte x => IsSingleBitSet((byte)x),
            byte x => x > 0 && (x & (x - 1)) == 0,
            short x => IsSingleBitSet((ushort)x),
            ushort x => x > 0 && (x & (x - 1)) == 0,
            int x => IsSingleBitSet((uint)x),
            uint x => x > 0 && (x & (x - 1)) == 0,
            long x => IsSingleBitSet((ulong)x),
            ulong x => x > 0 && (x & (x - 1)) == 0,
            _ => false,
        };
    }
}

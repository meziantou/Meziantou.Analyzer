using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Meziantou.Analyzer.Rules;

internal static class MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon
{
    internal const string HasDefaultValueKey = "HasDefaultValue";
    internal const string DefaultValueKey = "DefaultValue";

    /// <summary>
    /// The source text of the default value of the base parameter, when it references a symbol and may not bind in the override.
    /// The code fix uses it instead of <see cref="DefaultValueKey"/> when it binds to the same value in the override.
    /// </summary>
    internal const string DefaultValueSourceTextKey = "DefaultValueSourceText";

    /// <summary>Create the properties that describe the default value of a parameter of the base method.</summary>
    internal static ImmutableDictionary<string, string?> CreateProperties(IParameterSymbol parameter, CancellationToken cancellationToken)
    {
        ExpressionSyntax? defaultExpressionSyntax = null;
        foreach (var s in parameter.DeclaringSyntaxReferences)
        {
            var syntax = s.GetSyntax(cancellationToken);
            if (syntax is ParameterSyntax param)
            {
                defaultExpressionSyntax ??= param.Default?.Value;
            }
        }

        var properties = ImmutableDictionary<string, string?>.Empty
            .Add(HasDefaultValueKey, parameter.HasExplicitDefaultValue ? "true" : "false");
        if (!parameter.HasExplicitDefaultValue)
            return properties.Add(DefaultValueKey, value: null);

        // The source text only binds in the context of the base method, unless it does not reference any symbol.
        // Otherwise, a constant of a `using static` directive, a `using` alias, a type of the namespace of the base method, or a private constant
        // may not bind, or may bind to another symbol, in the override. The code fix uses the source text when it binds to the same value
        // in the override, and the expression created from the constant value otherwise.
        if (defaultExpressionSyntax is not null && IsContextFreeExpression(defaultExpressionSyntax))
            return properties.Add(DefaultValueKey, defaultExpressionSyntax.ToString());

        properties = properties.Add(DefaultValueKey, GetDefaultValueExpression(parameter));
        if (defaultExpressionSyntax is not null)
        {
            properties = properties.Add(DefaultValueSourceTextKey, defaultExpressionSyntax.ToString());
        }

        return properties;
    }

    private static bool IsContextFreeExpression(ExpressionSyntax expression)
    {
        foreach (var node in expression.DescendantNodesAndSelf())
        {
            // `double.NaN`, `int.MaxValue`: the member of a predefined type binds the same way in every context
            if (node is SimpleNameSyntax { Parent: MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax } memberAccess } name && memberAccess.Name == name)
                continue;

            if (node is NameSyntax)
                return false;
        }

        return true;
    }

    // The parameters declared in a referenced assembly have no syntax, and the source text of the other ones may not bind in the override,
    // so the expression is created from the constant value
    private static string? GetDefaultValueExpression(IParameterSymbol parameter)
    {
        var value = parameter.ExplicitDefaultValue;
        var type = parameter.Type;
        if (value is null)
            return type.IsReferenceType || type.OriginalDefinition.SpecialType is SpecialType.System_Nullable_T ? "null" : "default";

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullableType)
        {
            type = nullableType.TypeArguments[0];
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
        {
            var enumTypeName = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            foreach (var member in enumType.GetMembers())
            {
                if (member is IFieldSymbol { HasConstantValue: true } field && Equals(field.ConstantValue, value))
                    return enumTypeName + "." + IdentifierHelper.EscapeIdentifier(field.Name);
            }

            return GetLiteralExpression(value) switch
            {
                null => null,
                ['-', ..] literal => $"({enumTypeName})({literal})",
                var literal => $"({enumTypeName}){literal}",
            };
        }

        return GetLiteralExpression(value);
    }

    private static string? GetLiteralExpression(object value)
    {
        return value switch
        {
            bool boolean => boolean ? "true" : "false",
            string str => SyntaxFactory.Literal(str).Text,
            char c => SyntaxFactory.Literal(c).Text,
            sbyte number => SyntaxFactory.Literal(number).Text,
            byte number => SyntaxFactory.Literal(number).Text,
            short number => SyntaxFactory.Literal(number).Text,
            ushort number => SyntaxFactory.Literal(number).Text,
            int number => SyntaxFactory.Literal(number).Text,
            uint number => SyntaxFactory.Literal(number).Text,
            long number => SyntaxFactory.Literal(number).Text,
            ulong number => SyntaxFactory.Literal(number).Text,
            decimal number => SyntaxFactory.Literal(number).Text,
            float number when float.IsNaN(number) => "float.NaN",
            float number when float.IsPositiveInfinity(number) => "float.PositiveInfinity",
            float number when float.IsNegativeInfinity(number) => "float.NegativeInfinity",
            float number => SyntaxFactory.Literal(number).Text,
            double number when double.IsNaN(number) => "double.NaN",
            double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
            double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
            double number => SyntaxFactory.Literal(number).Text,
            _ => null,
        };
    }
}

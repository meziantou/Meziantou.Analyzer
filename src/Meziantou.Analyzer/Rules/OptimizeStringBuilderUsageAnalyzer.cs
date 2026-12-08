namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OptimizeStringBuilderUsageAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.OptimizeStringBuilderUsage,
        title: "Optimize StringBuilder usage",
        messageFormat: "{0}",
        RuleCategories.Performance,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.OptimizeStringBuilderUsage));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(compilationStartContext =>
        {
            var analyzerContext = new AnalyzerContext(compilationStartContext.Compilation);
            if (!analyzerContext.IsValid)
                return;

            compilationStartContext.RegisterOperationAction(analyzerContext.Analyze, OperationKind.Invocation);
        });
    }

    private sealed class AnalyzerContext
    {
        private readonly ITypeSymbol? _stringBuilderSymbol;
        private readonly ITypeSymbol? _formatProviderSymbol;
        private readonly HashSet<ISymbol> _appendOverloadTypes = new(SymbolEqualityComparer.Default);
        private readonly IMethodSymbol[] _appendJoinMethods = [];

        public AnalyzerContext(Compilation compilation)
        {
            _stringBuilderSymbol = compilation.GetCachedTypeByMetadataName("System.Text.StringBuilder");
            _formatProviderSymbol = compilation.GetCachedTypeByMetadataName("System.IFormatProvider");
            if (_stringBuilderSymbol is null)
                return;

            _appendJoinMethods = [.. _stringBuilderSymbol.GetMembers("AppendJoin").OfType<IMethodSymbol>().Where(static method => !method.IsStatic && method.DeclaredAccessibility == Accessibility.Public)];

            _appendOverloadTypes.AddIfNotNull(_stringBuilderSymbol);
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Int16));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Int32));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Int64));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_UInt16));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_UInt32));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_UInt64));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Boolean));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Byte));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_SByte));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Single));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Double));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Decimal));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_String));
            _appendOverloadTypes.AddIfNotNull(compilation.GetSpecialType(SpecialType.System_Char));

            // char[] is not included: char[].ToString() returns "System.Char[]", whereas Append(char[]) appends the characters.
            // ReadOnlySpan<char>.ToString() and ReadOnlyMemory<char>.ToString() return the characters.
            _appendOverloadTypes.AddIfNotNull(compilation.GetCachedTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(compilation.GetSpecialType(SpecialType.System_Char)));
            _appendOverloadTypes.AddIfNotNull(compilation.GetCachedTypeByMetadataName("System.ReadOnlyMemory`1")?.Construct(compilation.GetSpecialType(SpecialType.System_Char)));
        }

        public bool IsValid => _stringBuilderSymbol is not null;

        public void Analyze(OperationAnalysisContext context)
        {
            var operation = (IInvocationOperation)context.Operation;
            if (operation.Arguments.Length == 0)
                return;

            var method = operation.TargetMethod;
            if (!method.ContainingType.IsEqualTo(_stringBuilderSymbol))
                return;

            if (string.Equals(method.Name, nameof(StringBuilder.Append), System.StringComparison.Ordinal))
            {
                // Append(string, int, int) appends a substring, so the fixes of Append(string) would change the result or not compile
                if (method.Parameters is not [{ Type: var parameterType }] || !parameterType.IsString())
                    return;

                if (!IsOptimizable(context, operation, method.Name, operation.Arguments[0]))
                    return;
            }
            else if (string.Equals(method.Name, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
            {
                if (method.Parameters is not [{ Type: var parameterType }] || !parameterType.IsString())
                    return;

                if (!IsOptimizable(context, operation, method.Name, operation.Arguments[0]))
                    return;
            }
            else if (string.Equals(method.Name, nameof(StringBuilder.Insert), System.StringComparison.Ordinal))
            {
                if (method.Parameters.Length == 2 && method.Parameters[1].Type.IsString())
                {
                    if (!IsOptimizable(context, operation, method.Name, operation.Arguments[1]))
                        return;
                }
            }
            else if (string.Equals(method.Name, nameof(StringBuilder.AppendFormat), System.StringComparison.Ordinal))
            {
                AnalyzeAppendFormat(context, operation);
            }
        }

        private static ImmutableDictionary<string, string?> CreateProperties(OptimizeStringBuilderUsageData data)
        {
            return ImmutableDictionary.Create<string, string?>(StringComparer.Ordinal).Add(OptimizeStringBuilderUsageAnalyzerCommon.DataKey, data.ToString());
        }

        private void AnalyzeAppendFormat(OperationAnalysisContext context, IInvocationOperation operation)
        {
            var parameters = operation.TargetMethod.Parameters;
            if (parameters.Length == 0)
                return;

            var formatArgIndex = parameters[0].Type.IsEqualTo(_formatProviderSymbol) ? 1 : 0;
            if (formatArgIndex >= operation.Arguments.Length)
                return;

            var formatArg = operation.Arguments[formatArgIndex];
            if (!TryGetConstStringValue(formatArg.Value, out var formatString))
                return;

            if (OptimizeStringBuilderUsageAnalyzerCommon.TryGetCompositeFormatLiteralText(formatString, out _))
            {
                var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceAppendFormatWithAppend);
                context.ReportDiagnostic(Rule, properties, operation, "Replace AppendFormat with Append as the format string has no placeholders");
            }
        }

        private bool IsOptimizable(OperationAnalysisContext context, IOperation operation, string methodName, IArgumentOperation argument)
        {
            if (argument.ConstantValue.HasValue)
                return false;

            var value = argument.Value;
            if (value is IInterpolatedStringOperation)
            {
                if (TryGetConstStringValue(value, out var constValue))
                {
                    if (constValue.Length == 0)
                    {
                        if (string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                        {
                            var properties = CreateProperties(OptimizeStringBuilderUsageData.RemoveArgument);
                            context.ReportDiagnostic(Rule, properties, operation, "Remove the useless argument");
                        }
                        else
                        {
                            var properties = CreateProperties(OptimizeStringBuilderUsageData.RemoveMethod);
                            context.ReportDiagnostic(Rule, properties, operation, "Remove this no-op call");
                        }

                        return true;
                    }
                    else if (constValue.Length == 1)
                    {
                        // AppendLine has no overload taking a char
                        if (string.Equals(methodName, nameof(StringBuilder.Append), System.StringComparison.Ordinal) || string.Equals(methodName, nameof(StringBuilder.Insert), System.StringComparison.Ordinal))
                        {
                            var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceWithChar)
                                .Add(OptimizeStringBuilderUsageAnalyzerCommon.ConstantValueKey, constValue);
                            context.ReportDiagnostic(Rule, properties, argument, $"Replace {methodName}(string) with {methodName}(char)");
                            return true;
                        }
                    }

                    return false;
                }
                else
                {
                    if (string.Equals(methodName, nameof(StringBuilder.Insert), System.StringComparison.Ordinal))
                        return false;

                    var properties = CreateProperties(OptimizeStringBuilderUsageData.SplitStringInterpolation);
                    context.ReportDiagnostic(Rule, properties, operation, $"Replace string interpolation with multiple {methodName} calls or use an interpolated string");
                    return true;
                }
            }
            else if (TryGetConstStringValue(value, out var constValue))
            {
                if (constValue.Length == 0)
                {
                    if (string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                    {
                        var properties = CreateProperties(OptimizeStringBuilderUsageData.RemoveArgument);
                        context.ReportDiagnostic(Rule, properties, operation, "Remove the useless argument");
                    }
                    else
                    {
                        var properties = CreateProperties(OptimizeStringBuilderUsageData.RemoveMethod);
                        context.ReportDiagnostic(Rule, properties, operation, "Remove this no-op call");
                    }

                    return true;
                }
                else if (constValue.Length == 1)
                {
                    if (string.Equals(methodName, nameof(StringBuilder.Append), System.StringComparison.Ordinal) || string.Equals(methodName, nameof(StringBuilder.Insert), System.StringComparison.Ordinal))
                    {
                        var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceWithChar)
                            .Add(OptimizeStringBuilderUsageAnalyzerCommon.ConstantValueKey, constValue);
                        context.ReportDiagnostic(Rule, properties, argument, $"Replace {methodName}(string) with {methodName}(char)");
                        return true;
                    }
                }

                return false;
            }
            else if (value is IBinaryOperation binaryOperation)
            {
                if (string.Equals(methodName, nameof(StringBuilder.Append), System.StringComparison.Ordinal) || string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                {
                    if (binaryOperation.OperatorKind == BinaryOperatorKind.Add && value.Type.IsString())
                    {
                        if (IsConstString(binaryOperation.LeftOperand) && IsConstString(binaryOperation.RightOperand))
                            return false;

                        var properties = CreateProperties(OptimizeStringBuilderUsageData.SplitAddOperator);
                        context.ReportDiagnostic(Rule, properties, operation, $"Replace the string concatenation by multiple {methodName} calls");
                        return true;
                    }
                }
            }
            else if (value is IInvocationOperation invocationOperation)
            {
                var targetMethod = invocationOperation.TargetMethod;

                // Insert is excluded: the overloads below are the ones of Append, and StringBuilder has no
                // Insert counterpart for some of them (StringBuilder, ReadOnlyMemory<char>), so removing the
                // ToString call would not always compile
                if (methodName != "Insert" && string.Equals(targetMethod.Name, "ToString", System.StringComparison.Ordinal))
                {
                    if (targetMethod.Parameters.Length == 0 && targetMethod.ReturnType.IsString())
                    {
                        // Removing the ToString call is only valid when the Append overload of the type produces the same text
                        if (invocationOperation.Instance?.Type is not { } instanceType || !_appendOverloadTypes.Contains(instanceType))
                            return false;

                        var properties = CreateProperties(OptimizeStringBuilderUsageData.RemoveToString);
                        if (string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                        {
                            context.ReportDiagnostic(Rule, properties, operation, "Replace with Append().AppendLine()");
                        }
                        else
                        {
                            context.ReportDiagnostic(Rule, properties, operation, "Remove the ToString call");
                        }

                        return true;
                    }
                }
                else if (methodName != "Insert" && string.Equals(targetMethod.Name, nameof(string.Format), System.StringComparison.Ordinal) && targetMethod.ContainingType.IsString() && targetMethod.IsStatic)
                {
                    var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceStringFormatWithAppendFormat);
                    if (string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                    {
                        context.ReportDiagnostic(Rule, properties, operation, "Replace with AppendFormat().AppendLine()");
                    }
                    else
                    {
                        context.ReportDiagnostic(Rule, properties, operation, "Replace with AppendFormat()");
                    }

                    return true;
                }
                else if (methodName != "Insert" && string.Equals(targetMethod.Name, nameof(string.Join), System.StringComparison.Ordinal) && targetMethod.ContainingType.IsString() && targetMethod.IsStatic)
                {
                    // The arguments are moved to AppendJoin as-is, so it needs an overload with the same parameters.
                    // Join(string, string[], int, int) has no counterpart, and AppendJoin(string, params object[])
                    // would append the array and the range as three separate values.
                    if (HasEquivalentAppendJoinOverload(targetMethod))
                    {
                        var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceStringJoinWithAppendJoin);
                        if (string.Equals(methodName, nameof(StringBuilder.AppendLine), System.StringComparison.Ordinal))
                        {
                            context.ReportDiagnostic(Rule, properties, operation, "Replace with AppendJoin().AppendLine()");
                        }
                        else
                        {
                            context.ReportDiagnostic(Rule, properties, operation, "Replace with AppendJoin()");
                        }

                        return true;
                    }
                }
                else if (methodName != "Insert" && string.Equals(targetMethod.Name, nameof(string.Substring), System.StringComparison.Ordinal) && targetMethod.ContainingType.IsString())
                {
                    var properties = CreateProperties(OptimizeStringBuilderUsageData.ReplaceSubstring);
                    context.ReportDiagnostic(Rule, properties, operation, $"Use {methodName}(string, int, int) or {methodName}(ReadOnlySpan<char>) instead of Substring");
                    return true;
                }
            }

            return false;
        }

        private bool HasEquivalentAppendJoinOverload(IMethodSymbol joinMethod)
        {
            foreach (var appendJoinMethod in _appendJoinMethods)
            {
                if (IsEquivalentAppendJoinOverload(joinMethod, appendJoinMethod))
                    return true;
            }

            return false;
        }

        private static bool IsEquivalentAppendJoinOverload(IMethodSymbol joinMethod, IMethodSymbol appendJoinMethod)
        {
            if (joinMethod.Parameters.Length != appendJoinMethod.Parameters.Length)
                return false;

            // AppendJoin<T>(string, IEnumerable<T>) is the counterpart of Join<T>(string, IEnumerable<T>) and of Join(string, IEnumerable<string>)
            if (appendJoinMethod.IsGenericMethod)
            {
                if (appendJoinMethod.TypeParameters is not [var typeParameter])
                    return false;

                var typeArgument = InferTypeArgument(joinMethod, appendJoinMethod, typeParameter);
                if (typeArgument is null)
                    return false;

                appendJoinMethod = appendJoinMethod.Construct(typeArgument);
            }

            for (var i = 0; i < joinMethod.Parameters.Length; i++)
            {
                var joinParameter = joinMethod.Parameters[i];
                var appendJoinParameter = appendJoinMethod.Parameters[i];
                if (joinParameter.RefKind != appendJoinParameter.RefKind || joinParameter.IsParams != appendJoinParameter.IsParams)
                    return false;

                if (!joinParameter.Type.IsEqualTo(appendJoinParameter.Type))
                    return false;
            }

            return true;
        }

        private static ITypeSymbol? InferTypeArgument(IMethodSymbol joinMethod, IMethodSymbol appendJoinMethod, ITypeParameterSymbol typeParameter)
        {
            for (var i = 0; i < appendJoinMethod.Parameters.Length; i++)
            {
                if (appendJoinMethod.Parameters[i].Type is INamedTypeSymbol { TypeArguments: [var appendJoinTypeArgument] } appendJoinParameterType &&
                    appendJoinTypeArgument.IsEqualTo(typeParameter) &&
                    joinMethod.Parameters[i].Type is INamedTypeSymbol { TypeArguments: [var joinTypeArgument] } joinParameterType &&
                    joinParameterType.OriginalDefinition.IsEqualTo(appendJoinParameterType.OriginalDefinition))
                {
                    return joinTypeArgument;
                }
            }

            return null;
        }

        private static bool IsConstString(IOperation operation)
        {
            // 'a + b + c + ...' is a tree of binary operations as deep as the number of operands. The left operands are
            // handled by the loop instead of a recursive call, as thousands of operands would overflow the stack.
            while (true)
            {
                if (TryGetConstStringValue(operation, out _))
                    return true;

                // The compiler merges the constant chars and strings of a concatenation into a single string (e.g. " " + 'c' + " ")
                switch (operation)
                {
                    case IConversionOperation { IsImplicit: true, Operand.ConstantValue: { HasValue: true, Value: char } }:
                        return true;

                    case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } binaryOperation when binaryOperation.Type.IsString():
                        if (!IsConstString(binaryOperation.RightOperand))
                            return false;

                        operation = binaryOperation.LeftOperand;
                        break;

                    default:
                        return false;
                }
            }
        }

        private static bool TryGetConstStringValue(IOperation operation, [NotNullWhen(true)] out string? value)
        {
            var sb = ObjectPool.SharedStringBuilderPool.Get();
            try
            {
                if (OptimizeStringBuilderUsageAnalyzerCommon.TryGetConstStringValue(operation, sb))
                {
                    value = sb.ToString();
                    return true;
                }

                value = default;
                return false;
            }
            finally
            {
                ObjectPool.SharedStringBuilderPool.Return(sb);
            }
        }
    }
}

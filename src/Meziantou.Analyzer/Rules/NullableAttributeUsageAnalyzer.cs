namespace Meziantou.Analyzer.Rules;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NullableAttributeUsageAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        RuleIdentifiers.NotNullIfNotNullArgumentShouldExist,
        title: "Invalid parameter name for nullable attribute",
        messageFormat: "Parameter '{0}' does not exist",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.NotNullIfNotNullArgumentShouldExist));

    private static readonly DiagnosticDescriptor ConditionalAttributeRule = new(
        RuleIdentifiers.ConditionalNullableAttributeRequiresBooleanReturn,
        title: "Conditional nullable attribute requires a member that returns bool",
        messageFormat: "'{0}' has no effect because '{1}' does not return 'bool'",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.ConditionalNullableAttributeRequiresBooleanReturn));

    private static readonly DiagnosticDescriptor MemberNotNullRule = new(
        RuleIdentifiers.MemberNotNullAttributeShouldHaveAnEffect,
        title: "MemberNotNull attribute has no effect",
        messageFormat: "{0}",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.MemberNotNullAttributeShouldHaveAnEffect));

    private static readonly DiagnosticDescriptor DoesNotReturnIfRule = new(
        RuleIdentifiers.DoesNotReturnIfAttributeRequiresBooleanParameter,
        title: "DoesNotReturnIf attribute requires a bool parameter",
        messageFormat: "'DoesNotReturnIf' has no effect on parameter '{0}' of type '{1}'",
        RuleCategories.Design,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "",
        helpLinkUri: RuleIdentifiers.GetHelpUri(RuleIdentifiers.DoesNotReturnIfAttributeRequiresBooleanParameter));

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule, ConditionalAttributeRule, MemberNotNullRule, DoesNotReturnIfRule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureAnalysisOfGeneratedCode(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(ctx =>
        {
            var analyzerContext = new AnalyzerContext(ctx.Compilation);
            if (!analyzerContext.IsValid)
                return;

            ctx.RegisterSymbolAction(analyzerContext.AnalyzeMethod, SymbolKind.Method);
            ctx.RegisterSymbolAction(analyzerContext.AnalyzeProperty, SymbolKind.Property);
            ctx.RegisterSymbolAction(analyzerContext.AnalyzeNamedType, SymbolKind.NamedType);
        });
    }

    private sealed class AnalyzerContext(Compilation compilation)
    {
        private readonly INamedTypeSymbol? _notNullIfNotNullAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute");
        private readonly INamedTypeSymbol? _notNullWhenAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.NotNullWhenAttribute");
        private readonly INamedTypeSymbol? _maybeNullWhenAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute");
        private readonly INamedTypeSymbol? _memberNotNullAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.MemberNotNullAttribute");
        private readonly INamedTypeSymbol? _memberNotNullWhenAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute");
        private readonly INamedTypeSymbol? _doesNotReturnIfAttribute = compilation.GetCachedBestTypeByMetadataName("System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute");

        public bool IsValid => _notNullIfNotNullAttribute is not null
            || _notNullWhenAttribute is not null
            || _maybeNullWhenAttribute is not null
            || _memberNotNullAttribute is not null
            || _memberNotNullWhenAttribute is not null
            || _doesNotReturnIfAttribute is not null;

        public void AnalyzeMethod(SymbolAnalysisContext context)
        {
            AnalyzeMethod(context, (IMethodSymbol)context.Symbol);
        }

        // The symbol actions are not called for the Invoke method of a delegate, as it is implicitly declared
        public void AnalyzeNamedType(SymbolAnalysisContext context)
        {
            if (context.Symbol is INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invokeMethod })
            {
                AnalyzeMethod(context, invokeMethod);
            }
        }

        private void AnalyzeMethod(SymbolAnalysisContext context, IMethodSymbol method)
        {
            foreach (var attribute in method.GetReturnTypeAttributes())
            {
                AnalyzeNotNullIfNotNullAttribute(context, attribute, method, method);
            }

            foreach (var attribute in method.GetAttributes())
            {
                AnalyzeMemberNotNullAttribute(context, attribute, method, method.ReturnType);
            }

            // The parameters of the accessors of an indexer duplicate the parameters of the indexer
            if (method.AssociatedSymbol is IPropertySymbol)
                return;

            foreach (var parameter in method.Parameters)
            {
                AnalyzeParameter(context, parameter, method, method.ReturnType);
            }
        }

        public void AnalyzeProperty(SymbolAnalysisContext context)
        {
            var property = (IPropertySymbol)context.Symbol;
            foreach (var attribute in property.GetAttributes())
            {
                AnalyzeNotNullIfNotNullAttribute(context, attribute, property, property);
                AnalyzeMemberNotNullAttribute(context, attribute, property, property.Type);
            }

            foreach (var parameter in property.Parameters)
            {
                AnalyzeParameter(context, parameter, property, property.Type);
            }
        }

        private void AnalyzeParameter(SymbolAnalysisContext context, IParameterSymbol parameter, ISymbol declaringSymbol, ITypeSymbol returnType)
        {
            foreach (var attribute in parameter.GetAttributes())
            {
                AnalyzeNotNullIfNotNullAttribute(context, attribute, parameter, declaringSymbol);

                if (attribute.AttributeClass is not { } attributeClass)
                    continue;

                if (attributeClass.IsEqualTo(_notNullWhenAttribute) || attributeClass.IsEqualTo(_maybeNullWhenAttribute))
                {
                    if (!IsBoolean(returnType))
                    {
                        ReportOnAttribute(context, ConditionalAttributeRule, attribute, parameter, GetAttributeName(attributeClass), GetDisplayName(declaringSymbol));
                    }
                }
                else if (attributeClass.IsEqualTo(_doesNotReturnIfAttribute))
                {
                    if (!IsBoolean(parameter.Type) && !IsNullableBoolean(parameter.Type))
                    {
                        ReportOnAttribute(context, DoesNotReturnIfRule, attribute, parameter, parameter.Name, parameter.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
                    }
                }
            }
        }

        private void AnalyzeNotNullIfNotNullAttribute(SymbolAnalysisContext context, AttributeData attribute, ISymbol symbolToReport, ISymbol declaringSymbol)
        {
            if (!attribute.AttributeClass.IsEqualTo(_notNullIfNotNullAttribute))
                return;

            if (attribute.ConstructorArguments is [{ Value: string parameterName }] && !ParameterExists(declaringSymbol, parameterName))
            {
                ReportOnAttribute(context, Rule, attribute, symbolToReport, parameterName);
            }
        }

        private void AnalyzeMemberNotNullAttribute(SymbolAnalysisContext context, AttributeData attribute, ISymbol annotatedSymbol, ITypeSymbol returnType)
        {
            if (attribute.AttributeClass is not { } attributeClass)
                return;

            var isMemberNotNullWhen = attributeClass.IsEqualTo(_memberNotNullWhenAttribute);
            if (!isMemberNotNullWhen && !attributeClass.IsEqualTo(_memberNotNullAttribute))
                return;

            var attributeName = GetAttributeName(attributeClass);
            if (isMemberNotNullWhen && !IsBoolean(returnType))
            {
                ReportOnAttribute(context, ConditionalAttributeRule, attribute, annotatedSymbol, attributeName, GetDisplayName(annotatedSymbol));
                return;
            }

            if (attribute.AttributeConstructor is null || attribute.ConstructorArguments.IsEmpty)
                return;

            var members = attribute.ConstructorArguments[^1];
            if (members.Kind is TypedConstantKind.Array)
            {
                if (members.IsNull)
                    return;

                if (members.Values.IsEmpty)
                {
                    ReportOnAttribute(context, MemberNotNullRule, attribute, annotatedSymbol, $"'{attributeName}' does not name any member");
                    return;
                }

                foreach (var member in members.Values)
                {
                    if (member.Value is string memberName)
                    {
                        AnalyzeMemberName(context, attribute, annotatedSymbol, attributeName, memberName);
                    }
                }
            }
            else if (members.Value is string memberName)
            {
                AnalyzeMemberName(context, attribute, annotatedSymbol, attributeName, memberName);
            }
        }

        private static void AnalyzeMemberName(SymbolAnalysisContext context, AttributeData attribute, ISymbol annotatedSymbol, string attributeName, string memberName)
        {
            // An instance member can ensure that a static member is not null, but a static member has no instance to initialize
            if (!annotatedSymbol.IsStatic)
                return;

            if (IsInstanceFieldOrPropertyOnly(annotatedSymbol.ContainingType, memberName))
            {
                ReportOnAttribute(context, MemberNotNullRule, attribute, annotatedSymbol, $"'{attributeName}' cannot ensure that instance member '{memberName}' is not null as '{GetDisplayName(annotatedSymbol)}' is static");
            }
        }

        // Unknown members are reported by the compiler (CS8776)
        private static bool IsInstanceFieldOrPropertyOnly(INamedTypeSymbol? type, string memberName)
        {
            var found = false;
            for (var currentType = type; currentType is not null; currentType = currentType.BaseType)
            {
                foreach (var member in currentType.GetMembers(memberName))
                {
                    if (member.Kind is not (SymbolKind.Field or SymbolKind.Property))
                        continue;

                    if (member.IsStatic)
                        return false;

                    found = true;
                }
            }

            return found;
        }

        private static bool ParameterExists(ISymbol declaringSymbol, string parameterName)
        {
            // For a property, the name can also be the value parameter of the setter
            var parameters = declaringSymbol switch
            {
                IMethodSymbol method => method.Parameters,
                IPropertySymbol { SetMethod: { } setMethod } => setMethod.Parameters,
                IPropertySymbol property => property.Parameters,
                _ => ImmutableArray<IParameterSymbol>.Empty,
            };

            if (parameters.Any(p => p.Name == parameterName))
                return true;

            if (declaringSymbol.ContainingType?.ExtensionParameter?.Name == parameterName)
                return true;

            return false;
        }

        private static bool IsBoolean(ITypeSymbol type) => type.SpecialType is SpecialType.System_Boolean;

        private static bool IsNullableBoolean(ITypeSymbol type)
        {
            return type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [{ SpecialType: SpecialType.System_Boolean }] };
        }

        private static string GetAttributeName(INamedTypeSymbol attributeClass)
        {
            const string Suffix = "Attribute";
            var name = attributeClass.Name;
            return name.EndsWith(Suffix, StringComparison.Ordinal) ? name[..^Suffix.Length] : name;
        }

        private static string GetDisplayName(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);

        private static void ReportOnAttribute(SymbolAnalysisContext context, DiagnosticDescriptor rule, AttributeData attribute, ISymbol fallbackSymbol, params object?[] messageArgs)
        {
            if (attribute.ApplicationSyntaxReference is not null)
            {
                context.ReportDiagnostic(rule, attribute, messageArgs);
            }
            else
            {
                context.ReportDiagnostic(rule, fallbackSymbol, messageArgs);
            }
        }
    }
}

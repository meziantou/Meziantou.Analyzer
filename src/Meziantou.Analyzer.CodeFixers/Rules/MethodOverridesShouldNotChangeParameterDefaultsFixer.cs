using Microsoft.CodeAnalysis.Simplification;

namespace Meziantou.Analyzer.Rules;

[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class MethodOverridesShouldNotChangeParameterDefaultsFixer : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(RuleIdentifiers.MethodOverridesShouldNotChangeParameterDefaults);

    public override FixAllProvider GetFixAllProvider()
    {
        return WellKnownFixAllProviders.BatchFixer;
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var nodeToFix = root?.FindNode(context.Span, getInnermostNodeForTie: true);
        if (nodeToFix is not ParameterSyntax parameterSyntax)
            return;

        if (!context.Diagnostics[0].Properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.HasDefaultValueKey, out var hasValue))
            return;

        if (hasValue == "false")
        {
            var title = "Remove default value";
            var codeAction = CodeAction.Create(
                title,
                ct => RemoveValue(context.Document, parameterSyntax, ct),
                equivalenceKey: title);
            context.RegisterCodeFix(codeAction, context.Diagnostics);
        }
        else
        {
            var properties = context.Diagnostics[0].Properties;

            // The value is null when the analyzer cannot create an expression for the default value of the parameter
            properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.DefaultValueKey, out var value);

            // The source text of the base default value is kept when it binds to the same value in the override
            if (properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.DefaultValueSourceTextKey, out var sourceText) && sourceText is not null &&
                await BindsToBaseDefaultValueAsync(context.Document, parameterSyntax, sourceText, context.CancellationToken).ConfigureAwait(false))
            {
                value = sourceText;
            }

            if (value is null)
                return;

            var title = "Use parent's default value";
            var codeAction = CodeAction.Create(
                title,
                ct => Refactor(context.Document, parameterSyntax, value, ct),
                equivalenceKey: title);
            context.RegisterCodeFix(codeAction, context.Diagnostics);
        }
    }

    private static async Task<bool> BindsToBaseDefaultValueAsync(Document document, ParameterSyntax parameterSyntax, string expression, CancellationToken cancellationToken)
    {
        var defaultValue = SyntaxFactory.ParseExpression(expression);
        if (defaultValue.ContainsDiagnostics)
            return false;

        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
            return false;

        // Bind the expression as the default value of the parameter of the override, in a copy of the document
        var annotation = new SyntaxAnnotation();
        var newParameterSyntax = parameterSyntax.WithDefault(SyntaxFactory.EqualsValueClause(defaultValue)).WithAdditionalAnnotations(annotation);
        var newDocument = document.WithSyntaxRoot(root.ReplaceNode(parameterSyntax, newParameterSyntax));
        var newRoot = await newDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await newDocument.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (newRoot is null || semanticModel is null)
            return false;

        if (newRoot.GetAnnotatedNodes(annotation).FirstOrDefault() is not ParameterSyntax { Default: { } newDefault } newParameter)
            return false;

        // A name that is not accessible, or that is ambiguous, in the override
        if (semanticModel.GetDiagnostics(newDefault.Span, cancellationToken).Any(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error))
            return false;

        if (semanticModel.GetDeclaredSymbol(newParameter, cancellationToken) is not { HasExplicitDefaultValue: true, ContainingSymbol: IMethodSymbol method } parameter)
            return false;

        var baseMethod = method.IsOverride ? method.OverriddenMethod : method.GetImplementedInterfaceMember();
        if (baseMethod is null || parameter.Ordinal >= baseMethod.Parameters.Length)
            return false;

        // A name that binds to another constant in the override, such as a constant of the derived type
        var baseParameter = baseMethod.Parameters[parameter.Ordinal];
        return baseParameter.HasExplicitDefaultValue && Equals(baseParameter.ExplicitDefaultValue, parameter.ExplicitDefaultValue);
    }

    private static async Task<Document> RemoveValue(Document document, ParameterSyntax nodeToFix, CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        editor.ReplaceNode(nodeToFix, nodeToFix.WithDefault(null).WithoutTrailingSpacesTrivia());
        return editor.GetChangedDocument();
    }

    private static async Task<Document> Refactor(Document document, ParameterSyntax nodeToFix, string value, CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        // The expressions created from a referenced assembly use fully qualified names (global::Namespace.Enum.Member)
        // The type of a cast is not simplified when only the cast expression is annotated
        var defaultValue = SyntaxFactory.ParseExpression(value);
        defaultValue = defaultValue
            .ReplaceNodes(defaultValue.DescendantNodes().OfType<TypeSyntax>(), (_, type) => type.WithAdditionalAnnotations(Simplifier.Annotation))
            .WithAdditionalAnnotations(Simplifier.Annotation);
        editor.ReplaceNode(nodeToFix, nodeToFix.WithDefault(SyntaxFactory.EqualsValueClause(defaultValue)));
        return editor.GetChangedDocument();
    }
}

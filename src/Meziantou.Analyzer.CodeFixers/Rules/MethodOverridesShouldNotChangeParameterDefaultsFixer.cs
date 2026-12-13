using Microsoft.CodeAnalysis.Simplification;

namespace Meziantou.Analyzer.Rules;

[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class MethodOverridesShouldNotChangeParameterDefaultsFixer : CodeFixProvider
{
    private const string RemoveDefaultValueTitle = "Remove default value";
    private const string UseParentDefaultValueTitle = "Use parent's default value";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(RuleIdentifiers.MethodOverridesShouldNotChangeParameterDefaults);

    public override FixAllProvider GetFixAllProvider()
    {
        return MethodOverridesFixAllProvider.Instance;
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var nodeToFix = root?.FindNode(context.Span, getInnermostNodeForTie: true);
        if (nodeToFix is not ParameterSyntax parameterSyntax)
            return;

        var diagnostic = context.Diagnostics[0];
        if (GetTitle(diagnostic) is not { } title)
            return;

        var changes = await GetChangesAsync(context.Document, parameterSyntax, diagnostic, context.CancellationToken).ConfigureAwait(false);
        if (changes is null)
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                title,
                ct => ApplyChangesAsync(context.Document, changes, ct),
                equivalenceKey: title),
            context.Diagnostics);
    }

    private static string? GetTitle(Diagnostic diagnostic)
    {
        if (!diagnostic.Properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.HasDefaultValueKey, out var hasValue))
            return null;

        return hasValue == "false" ? RemoveDefaultValueTitle : UseParentDefaultValueTitle;
    }

    /// <summary>
    /// Get the parameters to change, with their new default value, or <see langword="null"/> to remove their default value.
    /// </summary>
    /// <returns><see langword="null"/> when the code cannot be fixed.</returns>
    private static async Task<List<(ParameterSyntax Parameter, string? Value)>?> GetChangesAsync(Document document, ParameterSyntax parameterSyntax, Diagnostic diagnostic, CancellationToken cancellationToken)
    {
        if (GetTitle(diagnostic) is RemoveDefaultValueTitle)
            return GetDefaultValuesToRemove(parameterSyntax);

        return await GetDefaultValuesToSetAsync(document, parameterSyntax, diagnostic.Properties, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Get the default values to remove. The parameters that precede a required parameter must be required (CS1737), so their default values are also removed.
    /// </summary>
    private static List<(ParameterSyntax Parameter, string? Value)> GetDefaultValuesToRemove(ParameterSyntax parameterSyntax)
    {
        var result = new List<(ParameterSyntax Parameter, string? Value)> { (parameterSyntax, null) };
        if (parameterSyntax.Parent is ParameterListSyntax parameterList)
        {
            foreach (var parameter in parameterList.Parameters)
            {
                if (parameter == parameterSyntax)
                    break;

                if (parameter.Default is not null)
                {
                    result.Add((parameter, null));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Get the default values to set. The parameters that follow an optional parameter must be optional (CS1737), so the ones that do not have a
    /// default value also get the default value of the base method.
    /// </summary>
    /// <returns><see langword="null"/> when the code would not compile, as the default value of a parameter cannot be determined.</returns>
    private static async Task<List<(ParameterSyntax Parameter, string? Value)>?> GetDefaultValuesToSetAsync(Document document, ParameterSyntax parameterSyntax, ImmutableDictionary<string, string?> properties, CancellationToken cancellationToken)
    {
        var value = await GetDefaultValueAsync(document, parameterSyntax, properties, cancellationToken).ConfigureAwait(false);
        if (value is null)
            return null;

        var result = new List<(ParameterSyntax Parameter, string? Value)> { (parameterSyntax, value) };
        if (parameterSyntax.Parent is not ParameterListSyntax parameterList)
            return result;

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (semanticModel?.GetDeclaredSymbol(parameterSyntax, cancellationToken) is not { ContainingSymbol: IMethodSymbol method } parameter || GetBaseMethod(method) is not { } baseMethod)
            return null;

        for (var i = parameter.Ordinal + 1; i < method.Parameters.Length; i++)
        {
            if (method.Parameters[i].IsOptional || method.Parameters[i].IsParams)
                continue;

            if (i >= baseMethod.Parameters.Length || i >= parameterList.Parameters.Count || !baseMethod.Parameters[i].HasExplicitDefaultValue)
                return null;

            var followingParameterProperties = MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.CreateProperties(baseMethod.Parameters[i], cancellationToken);
            var followingValue = await GetDefaultValueAsync(document, parameterList.Parameters[i], followingParameterProperties, cancellationToken).ConfigureAwait(false);
            if (followingValue is null)
                return null;

            result.Add((parameterList.Parameters[i], followingValue));
        }

        return result;
    }

    private static async Task<string?> GetDefaultValueAsync(Document document, ParameterSyntax parameterSyntax, ImmutableDictionary<string, string?> properties, CancellationToken cancellationToken)
    {
        // The source text of the base default value is kept when it binds to the same value in the override
        if (properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.DefaultValueSourceTextKey, out var sourceText) && sourceText is not null &&
            await BindsToBaseDefaultValueAsync(document, parameterSyntax, sourceText, cancellationToken).ConfigureAwait(false))
        {
            return sourceText;
        }

        // The value is null when the analyzer cannot create an expression for the default value of the parameter
        properties.TryGetValue(MethodOverridesShouldNotChangeParameterDefaultsAnalyzerCommon.DefaultValueKey, out var value);
        return value;
    }

    private static IMethodSymbol? GetBaseMethod(IMethodSymbol method) => method.IsOverride ? method.OverriddenMethod : method.GetImplementedInterfaceMember();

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

        var baseMethod = GetBaseMethod(method);
        if (baseMethod is null || parameter.Ordinal >= baseMethod.Parameters.Length)
            return false;

        // A name that binds to another constant in the override, such as a constant of the derived type
        var baseParameter = baseMethod.Parameters[parameter.Ordinal];
        return baseParameter.HasExplicitDefaultValue && Equals(baseParameter.ExplicitDefaultValue, parameter.ExplicitDefaultValue);
    }

    private static async Task<Document> ApplyChangesAsync(Document document, IEnumerable<(ParameterSyntax Parameter, string? Value)> changes, CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        foreach (var (parameter, value) in changes)
        {
            if (value is null)
            {
                editor.ReplaceNode(parameter, parameter.WithDefault(null).WithoutTrailingSpacesTrivia());
                continue;
            }

            // The expressions created from a referenced assembly use fully qualified names (global::Namespace.Enum.Member)
            // The type of a cast is not simplified when only the cast expression is annotated
            var defaultValue = SyntaxFactory.ParseExpression(value);
            defaultValue = defaultValue
                .ReplaceNodes(defaultValue.DescendantNodes().OfType<TypeSyntax>(), (_, type) => type.WithAdditionalAnnotations(Simplifier.Annotation))
                .WithAdditionalAnnotations(Simplifier.Annotation);
            editor.ReplaceNode(parameter, parameter.WithDefault(SyntaxFactory.EqualsValueClause(defaultValue)));
        }

        return editor.GetChangedDocument();
    }

    /// <summary>
    /// The fixes of the parameters of a method overlap, as fixing a parameter can also change the other ones, so the batch fixer would skip some of them.
    /// </summary>
    private sealed class MethodOverridesFixAllProvider : DocumentBasedFixAllProvider
    {
        public static MethodOverridesFixAllProvider Instance { get; } = new();

        protected override async Task<Document?> FixAllAsync(FixAllContext fixAllContext, Document document, ImmutableArray<Diagnostic> diagnostics)
        {
            var cancellationToken = fixAllContext.CancellationToken;
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root is null)
                return document;

            var allChanges = new Dictionary<ParameterSyntax, string?>();
            foreach (var diagnostic in diagnostics)
            {
                if (GetTitle(diagnostic) != fixAllContext.CodeActionEquivalenceKey)
                    continue;

                if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true) is not ParameterSyntax parameterSyntax)
                    continue;

                var changes = await GetChangesAsync(document, parameterSyntax, diagnostic, cancellationToken).ConfigureAwait(false);
                if (changes is null)
                    continue;

                foreach (var (parameter, value) in changes)
                {
                    allChanges[parameter] = value;
                }
            }

            return await ApplyChangesAsync(document, allChanges.Select(change => (change.Key, change.Value)), cancellationToken).ConfigureAwait(false);
        }
    }
}

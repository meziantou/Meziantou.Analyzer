using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Simplification;

namespace Meziantou.Analyzer.Internals;

/// <summary>
/// Adds <see cref="RegexOptions.ExplicitCapture"/> to the options of a regex. The unnamed groups are no longer captured,
/// which silently breaks the code that reads them (<c>match.Groups[1]</c>, <c>$1</c>, <c>Regex.Split</c>, ...).
/// </summary>
internal static class RegexExplicitCaptureHelper
{
    // Matches the constructs that can reference an unnamed group. False positives are fine, as they only prevent the fix from being offered:
    // - backreferences: \1, \k<1>, \k'1', \<1>, \'1'
    // - conditional groups: (?(1)yes|no)
    // - balancing groups: (?<-1>), (?<name-1>), (?'name-1')
    private static readonly Regex GroupReferenceRegex = new(@"\\[1-9k<']|\(\?\(|\(\?[<'](?![=!])[^>'()]*-", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, Regex.InfiniteMatchTimeout);

    /// <summary>Registers the code fix when the ability of the code to observe the unnamed groups is the expected one.</summary>
    /// <param name="canObserveUnnamedGroups">
    /// <see langword="false"/> to only register the fix when the way the regex is used proves that nothing reads the unnamed groups;
    /// <see langword="true"/> to only register it in the other cases, such as when the <c>Regex</c> or the <c>Match</c> is stored or returned.
    /// </param>
    public static async Task RegisterCodeFixAsync(CodeFixContext context, string title, bool canObserveUnnamedGroups)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var nodeToFix = root?.FindNode(context.Span, getInnermostNodeForTie: true);
        if (nodeToFix is null)
            return;

        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
            return;

        var regexOptionsType = semanticModel.Compilation.GetTypeByMetadataName("System.Text.RegularExpressions.RegexOptions");
        if (regexOptionsType is null)
            return;

        if (!TryGetRegexUsage(nodeToFix, semanticModel, regexOptionsType, context.CancellationToken, out var optionsExpression, out var pattern, out var canObserveGroups))
            return;

        if (canObserveGroups != canObserveUnnamedGroups)
            return;

        // The option would break the regex itself: the reference would be invalid or would target another group
        if (pattern is null || GroupReferenceRegex.IsMatch(pattern))
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                title,
                ct => AddExplicitCaptureOption(context.Document, optionsExpression, regexOptionsType, ct),
                equivalenceKey: title),
            context.Diagnostics);
    }

    private static async Task<Document> AddExplicitCaptureOption(Document document, ExpressionSyntax expressionToFix, INamedTypeSymbol regexOptionsType, CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        var explicitCapture = (ExpressionSyntax)editor.Generator.MemberAccessExpression(
            editor.Generator.TypeExpression(regexOptionsType, addImport: true).WithAdditionalAnnotations(Simplifier.AddImportsAnnotation),
            nameof(RegexOptions.ExplicitCapture));

        var updatedExpression = expressionToFix switch
        {
            // The operator '|' cannot be applied to the default literal
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.DefaultLiteralExpression) => explicitCapture,
            ConditionalExpressionSyntax conditional => CombineOptions(SyntaxFactory.ParenthesizedExpression(conditional.WithoutTrivia())),
            _ => CombineOptions(expressionToFix),
        };

        editor.ReplaceNode(expressionToFix, updatedExpression.WithTriviaFrom(expressionToFix));
        return editor.GetChangedDocument();

        ExpressionSyntax CombineOptions(ExpressionSyntax options) => SyntaxFactory.BinaryExpression(SyntaxKind.BitwiseOrExpression, options, explicitCapture);
    }

    private static bool TryGetRegexUsage(SyntaxNode node, SemanticModel semanticModel, ITypeSymbol regexOptionsType, CancellationToken cancellationToken, [NotNullWhen(true)] out ExpressionSyntax? optionsExpression, out string? pattern, out bool canObserveGroups)
    {
        optionsExpression = null;
        pattern = null;

        // [GeneratedRegex(pattern, options)]: the regex can be used anywhere
        canObserveGroups = true;
        if (node.FirstAncestorOrSelf<AttributeSyntax>() is { ArgumentList: { } attributeArguments } attribute)
        {
            if (semanticModel.GetSymbolInfo(attribute, cancellationToken).Symbol is not IMethodSymbol constructor)
                return false;

            foreach (var attributeArgument in attributeArguments.Arguments)
            {
                var parameter = GetParameter(attributeArguments, attributeArgument, constructor);
                if (parameter is null)
                    continue;

                if (parameter.Type.IsEqualTo(regexOptionsType))
                {
                    optionsExpression = attributeArgument.Expression;
                }
                else if (parameter is { Name: "pattern", Type.SpecialType: SpecialType.System_String })
                {
                    pattern = semanticModel.GetConstantValue(attributeArgument.Expression, cancellationToken).Value as string;
                }
            }

            return optionsExpression is not null;
        }

        var argumentSyntax = node.FirstAncestorOrSelf<ArgumentSyntax>();
        if (argumentSyntax is null || semanticModel.GetOperation(argumentSyntax, cancellationToken) is not IArgumentOperation argument || argument.Parameter?.Type.IsEqualTo(regexOptionsType) is not true)
            return false;

        optionsExpression = argumentSyntax.Expression;
        switch (argument.Parent)
        {
            // Regex.IsMatch(input, pattern, options)
            case IInvocationOperation invocation:
                pattern = GetConstantString(invocation.Arguments, "pattern", cancellationToken);
                canObserveGroups = !IsResultIndependentOfGroups(invocation, cancellationToken);
                return true;

            // new Regex(pattern, options).IsMatch(input)
            case IObjectCreationOperation creation:
                pattern = GetConstantString(creation.Arguments, "pattern", cancellationToken);
                canObserveGroups = creation.Parent is not IInvocationOperation parent || parent.Instance != creation || !IsResultIndependentOfGroups(parent, cancellationToken);
                return true;

            default:
                return false;
        }
    }

    private static IParameterSymbol? GetParameter(AttributeArgumentListSyntax arguments, AttributeArgumentSyntax argument, IMethodSymbol constructor)
    {
        // A property or field initializer is not a constructor parameter
        if (argument.NameEquals is not null)
            return null;

        if (argument.NameColon is not null)
            return constructor.Parameters.FirstOrDefault(parameter => parameter.Name == argument.NameColon.Name.Identifier.ValueText);

        var index = arguments.Arguments.IndexOf(argument);
        return index < constructor.Parameters.Length ? constructor.Parameters[index] : null;
    }

    /// <summary>Indicates whether the code using the result of a <c>Regex</c> method cannot observe the captured groups.</summary>
    private static bool IsResultIndependentOfGroups(IInvocationOperation invocation, CancellationToken cancellationToken)
    {
        return invocation.TargetMethod.Name switch
        {
            // EnumerateMatches only exposes the index and the length of the matches, and unlike Split, EnumerateSplits ignores the captured groups
            "IsMatch" or "Count" or "EnumerateMatches" or "EnumerateSplits" => true,

            // The replacement can reference the groups using $1, ${1}, or $+, and a MatchEvaluator can read them
            "Replace" => GetConstantString(invocation.Arguments, "replacement", cancellationToken) is { } replacement && !replacement.Contains('$', StringComparison.Ordinal),

            "Match" => invocation.Parent switch
            {
                IPropertyReferenceOperation property => property.Instance == invocation && property.Property.Name is "Success" or "Value" or "ValueSpan" or "Index" or "Length",
                IInvocationOperation parent => parent.Instance == invocation && parent.TargetMethod.Name is "ToString",
                _ => false,
            },

            "Matches" => invocation.Parent is IPropertyReferenceOperation { Property.Name: "Count" } property && property.Instance == invocation,

            // Regex.Split adds the captured groups to the result
            _ => false,
        };
    }

    private static string? GetConstantString(ImmutableArray<IArgumentOperation> arguments, string parameterName, CancellationToken cancellationToken)
    {
        var argument = arguments.FirstOrDefault(argument => argument.Parameter?.Name == parameterName);
        if (argument is not null && argument.Value.TryGetConstantValue(out var value, cancellationToken))
            return value as string;

        return null;
    }
}

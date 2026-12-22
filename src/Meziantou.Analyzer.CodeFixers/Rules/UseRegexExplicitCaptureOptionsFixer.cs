using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Simplification;

namespace Meziantou.Analyzer.Rules;

/// <summary>
/// Adds <see cref="RegexOptions.ExplicitCapture"/> to the options of a regex. The unnamed groups are no longer captured,
/// which silently breaks the code that reads them (<c>match.Groups[1]</c>, <c>$1</c>, <c>\1</c>, <c>Regex.Split</c>, ...).
/// So, the fix is only offered when the way the regex is used proves that nothing reads the groups. This is never the case
/// when the <c>Regex</c> or the <c>Match</c> is stored or returned, including for the members decorated with <c>[GeneratedRegex]</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class UseRegexExplicitCaptureOptionsFixer : CodeFixProvider
{
    // Matches the constructs that can reference an unnamed group. False positives are fine, as they only prevent the fix from being offered:
    // - backreferences: \1, \k<1>, \k'1', \<1>, \'1'
    // - conditional groups: (?(1)yes|no)
    // - balancing groups: (?<-1>), (?<name-1>), (?'name-1')
    private static readonly Regex GroupReferenceRegex = new(@"\\[1-9k<']|\(\?\(|\(\?[<'](?![=!])[^>'()]*-", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, Regex.InfiniteMatchTimeout);

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(RuleIdentifiers.UseRegexExplicitCaptureOptions);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var argumentSyntax = root?.FindNode(context.Span, getInnermostNodeForTie: true).FirstAncestorOrSelf<ArgumentSyntax>();
        if (argumentSyntax is null)
            return;

        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel is null)
            return;

        var regexOptionsType = semanticModel.Compilation.GetTypeByMetadataName("System.Text.RegularExpressions.RegexOptions");
        if (regexOptionsType is null)
            return;

        if (semanticModel.GetOperation(argumentSyntax, context.CancellationToken) is not IArgumentOperation argument || argument.Parameter?.Type.IsEqualTo(regexOptionsType) is not true)
            return;

        if (!AreUnnamedGroupsUnused(argument, context.CancellationToken))
            return;

        var title = "Add RegexOptions.ExplicitCapture";
        context.RegisterCodeFix(
            CodeAction.Create(
                title,
                ct => AddExplicitCaptureOption(context.Document, argumentSyntax.Expression, regexOptionsType, ct),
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

    private static bool AreUnnamedGroupsUnused(IArgumentOperation optionsArgument, CancellationToken cancellationToken)
    {
        return optionsArgument.Parent switch
        {
            // Regex.IsMatch(input, pattern, options)
            IInvocationOperation invocation => !PatternMayReferenceGroups(invocation.Arguments, cancellationToken) && IsResultIndependentOfGroups(invocation, cancellationToken),

            // new Regex(pattern, options).IsMatch(input)
            IObjectCreationOperation { Parent: IInvocationOperation invocation } creation when invocation.Instance == creation => !PatternMayReferenceGroups(creation.Arguments, cancellationToken) && IsResultIndependentOfGroups(invocation, cancellationToken),

            _ => false,
        };
    }

    private static bool PatternMayReferenceGroups(ImmutableArray<IArgumentOperation> arguments, CancellationToken cancellationToken)
    {
        return GetConstantString(arguments, "pattern", cancellationToken) is not { } pattern || GroupReferenceRegex.IsMatch(pattern);
    }

    /// <summary>Indicates whether the code using the result of a <c>Regex</c> method cannot observe the captured groups.</summary>
    private static bool IsResultIndependentOfGroups(IInvocationOperation invocation, CancellationToken cancellationToken)
    {
        return invocation.TargetMethod.Name switch
        {
            "IsMatch" or "Count" => true,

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

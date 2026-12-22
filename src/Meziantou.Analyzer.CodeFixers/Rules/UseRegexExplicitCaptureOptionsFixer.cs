namespace Meziantou.Analyzer.Rules;

/// <summary>
/// Adds <c>RegexOptions.ExplicitCapture</c> when the way the regex is used proves that nothing reads the unnamed groups.
/// The other cases are handled by <see cref="UseRegexExplicitCaptureOptionsUnsafeFixer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class UseRegexExplicitCaptureOptionsFixer : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(RuleIdentifiers.UseRegexExplicitCaptureOptions);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        return RegexExplicitCaptureHelper.RegisterCodeFixAsync(context, "Add RegexOptions.ExplicitCapture", canObserveUnnamedGroups: false);
    }
}

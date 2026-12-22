namespace Meziantou.Analyzer.Rules;

/// <summary>
/// Adds <c>RegexOptions.ExplicitCapture</c> when the unnamed groups are read, or may be read, by the code using the regex.
/// This must not be merged with <see cref="UseRegexExplicitCaptureOptionsFixer"/>: <c>dotnet format</c> applies the first code fix
/// a provider registers to the whole solution. Not supporting Fix All is what prevents it from applying this one.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class UseRegexExplicitCaptureOptionsUnsafeFixer : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(RuleIdentifiers.UseRegexExplicitCaptureOptions);

    public override FixAllProvider? GetFixAllProvider() => null;

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        return RegexExplicitCaptureHelper.RegisterCodeFixAsync(context, "Add RegexOptions.ExplicitCapture (may change behavior)", canObserveUnnamedGroups: true);
    }
}

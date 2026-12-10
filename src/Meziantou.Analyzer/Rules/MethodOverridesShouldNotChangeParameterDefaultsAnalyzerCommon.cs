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
}

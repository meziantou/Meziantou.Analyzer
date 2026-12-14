using Meziantou.Framework;

namespace Meziantou.Analyzer.Fuzz;

/// <summary>
/// The environment variables that configure the harness. The fuzzer loads the harness in its own process,
/// so the settings of the fuzzing session cannot be passed on the command line.
/// </summary>
internal static class FuzzEnvironment
{
    /// <summary>The folder where the findings are saved. Nothing is saved when it is not set.</summary>
    public const string FindingsDirectoryVariable = "FUZZ_FINDINGS_DIR";

    /// <summary>A file listing the full names of the analyzers and code fixers not to run, one per line, such as the ones that already crashed the process.</summary>
    public const string SuppressedComponentsFileVariable = "FUZZ_SUPPRESSED_FILE";

    /// <summary>When set, the harness throws for the finding with this signature, so the fuzzer can minimize its input, and saves nothing.</summary>
    public const string TargetSignatureVariable = "FUZZ_TARGET_SIGNATURE";

    /// <summary>The folder where the harness writes each input while it runs, see <see cref="RunningInput"/>.</summary>
    public const string RunningInputsDirectoryVariable = "FUZZ_RUNNING_INPUTS_DIR";

    public static FullPath? FindingsDirectory => GetPath(FindingsDirectoryVariable);

    public static FullPath? SuppressedComponentsFile => GetPath(SuppressedComponentsFileVariable);

    public static string? TargetSignature => GetString(TargetSignatureVariable);

    public static FullPath? RunningInputsDirectory => GetPath(RunningInputsDirectoryVariable);

    public static IReadOnlySet<string> GetSuppressedComponents() => ReadSuppressedComponents(SuppressedComponentsFile);

    public static IReadOnlySet<string> ReadSuppressedComponents(FullPath? suppressedComponentsFile)
    {
        if (suppressedComponentsFile is not { } path || !File.Exists(path))
            return new HashSet<string>(StringComparer.Ordinal);

        return File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line.Length > 0).ToHashSet(StringComparer.Ordinal);
    }

    private static string? GetString(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    private static FullPath? GetPath(string name) => GetString(name) is { } value ? FullPath.FromPath(value) : null;
}

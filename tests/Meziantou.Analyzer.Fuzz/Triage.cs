using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Meziantou.Framework;

namespace Meziantou.Analyzer.Fuzz;

/// <summary>
/// Find the analyzer or the code fixer responsible for an input that stops the fuzzed process: the process crashed, or did not complete in time.
/// </summary>
internal static class Triage
{
    public static async Task<int> RunCommandAsync(CommandLineArguments arguments)
    {
        var input = FullPath.FromPath(arguments.GetRequiredString("input"));
        var timeout = TimeSpan.FromSeconds(arguments.GetInt32("timeout", 60));

        var finding = await RunAsync(input, FuzzEnvironment.SuppressedComponentsFile, timeout, CancellationToken.None).ConfigureAwait(false);
        if (finding is null)
        {
            Console.WriteLine("The input does not reproduce the issue");
            return 0;
        }

        Console.WriteLine(JsonSerializer.Serialize(finding, FindingStore.JsonOptions));
        return 1;
    }

    /// <summary>Find the component responsible for the input, or <see langword="null"/> when the input does not reproduce the issue.</summary>
    /// <param name="suppressedComponentsFile">The components not to run, so an input is not blamed on a component that is already known.</param>
    public static async Task<Finding?> RunAsync(FullPath input, FullPath? suppressedComponentsFile, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var environment = GetReplayEnvironment(suppressedComponentsFile);
        var result = await ChildProcess.RunHarnessAsync(["repro", input], environment, timeout, cancellationToken).ConfigureAwait(false);
        if (result.TimedOut)
            return await FindComponentThatDoesNotCompleteAsync(input, suppressedComponentsFile, timeout, cancellationToken).ConfigureAwait(false);

        if (!result.IsHarnessCrash)
            return null;

        var output = result.Output;
        var frames = StackTraceParser.GetAnalyzerFrames(output);
        var component = Components.FindByStackFrames(frames);
        return new Finding
        {
            Kind = FindingKind.Crash,
            Component = component is null ? "unknown" : Components.GetName(component),
            DiagnosticIds = component is null ? [] : Components.GetDiagnosticIds(component),
            Message = GetCrashReason(output),
            StackTrace = StackTraceParser.GetFrameLines(output, maxCount: 100),
            Frames = frames,
        };
    }

    private static string? GetCrashReason(string output)
    {
        if (output.Contains("Stack overflow", StringComparison.Ordinal))
            return "stack overflow";

        if (output.Contains("OutOfMemoryException", StringComparison.Ordinal))
            return "out of memory";

        return output.Split('\n').FirstOrDefault(line => line.StartsWith("Unhandled exception.", StringComparison.Ordinal))?.Trim();
    }

    /// <summary>
    /// Replay the input with groups of components, keeping the group that does not complete, until one component remains.
    /// The analyzers run without the code fixers first, as the code fixers need the diagnostics of all the analyzers.
    /// </summary>
    private static async Task<Finding?> FindComponentThatDoesNotCompleteAsync(FullPath input, FullPath? suppressedComponentsFile, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var environment = GetReplayEnvironment(suppressedComponentsFile);
        var suppressedComponents = FuzzEnvironment.ReadSuppressedComponents(suppressedComponentsFile);
        var analyzersResult = await ChildProcess.RunHarnessAsync(["repro", "--no-fixes", input], environment, timeout, cancellationToken).ConfigureAwait(false);
        ImmutableArray<object> candidates;
        string[] extraArguments;
        if (analyzersResult.TimedOut)
        {
            // The compiler can hang on invalid code, such as a parameter whose default value uses a method group of its own method.
            // Every group of analyzers then times out, and the first analyzer would be blamed, so the input is compiled without analyzers first.
            var compilerResult = await ChildProcess.RunHarnessAsync(["repro", "--no-analyzers", input], environment, timeout, cancellationToken).ConfigureAwait(false);
            if (compilerResult.TimedOut)
            {
                return new Finding
                {
                    Kind = FindingKind.CompilerTimeout,
                    Component = "Microsoft.CodeAnalysis.CSharp",
                    Message = $"The input is not compiled within {timeout.TotalSeconds:F0} seconds",
                };
            }

            candidates = [.. Components.Analyzers.Where(component => !suppressedComponents.Contains(Components.GetName(component)))];
            extraArguments = ["--no-fixes"];
        }
        else
        {
            candidates = [.. Components.CodeFixProviders.Where(component => !suppressedComponents.Contains(Components.GetName(component)))];
            extraArguments = [];
        }

        var groupCount = Math.Max(2, Environment.ProcessorCount);
        while (candidates.Length > 1)
        {
            var groups = candidates.Chunk((candidates.Length + groupCount - 1) / groupCount).ToList();
            var results = await Task.WhenAll(groups.Select(group =>
                ChildProcess.RunHarnessAsync(["repro", "--only", string.Join(',', group.Select(Components.GetName)), .. extraArguments, input], environment, timeout, cancellationToken))).ConfigureAwait(false);

            var index = Array.FindIndex(results, result => result.TimedOut);
            if (index < 0)
            {
                // The components only hang together, or the hang is not deterministic
                candidates = [];
                break;
            }

            candidates = [.. groups[index]];
        }

        var component = candidates.Length is 1 ? candidates[0] : null;
        return new Finding
        {
            Kind = FindingKind.Timeout,
            Component = component is null ? "unknown" : Components.GetName(component),
            DiagnosticIds = component is null ? [] : Components.GetDiagnosticIds(component),
            Message = $"The input is not analyzed within {timeout.TotalSeconds:F0} seconds",
        };
    }

    private static Dictionary<string, string?> GetReplayEnvironment(FullPath? suppressedComponentsFile)
    {
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FuzzEnvironment.SuppressedComponentsFileVariable] = suppressedComponentsFile?.Value,

            // The limit dotnet-fuzz sets for the memory limit of the target (3 GB), so an input that allocates without limit fails in the same way
            ["DOTNET_GCHeapHardLimit"] = "0xC0000000",
        };
    }

    public static string ReadInput(FullPath path) => Encoding.UTF8.GetString(File.ReadAllBytes(path));
}

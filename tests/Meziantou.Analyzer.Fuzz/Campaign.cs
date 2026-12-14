using System.Globalization;
using System.Text.Json;
using Meziantou.Framework;

namespace Meziantou.Analyzer.Fuzz;

/// <summary>
/// A fuzzing session: run <c>dotnet fuzz</c> with one worker per core, triage the inputs that kill a worker while the others keep fuzzing,
/// then minimize the corpus for the next session, replay the inputs of the findings in new processes, and minimize the inputs that reproduce them.
/// </summary>
/// <remarks>
/// The output folder contains:
/// <list type="bullet">
///   <item><c>seeds/</c>: the snippets of the tests</item>
///   <item><c>corpus/</c>: the inputs of the previous corpus, and the ones discovered by the workers, shared by all of them</item>
///   <item><c>corpus-merged/</c>: the minimal corpus that covers the same code as the corpus, and the state of the fuzzer, for the next session</item>
///   <item><c>findings/</c>: one folder per finding, see <see cref="FindingStore"/></item>
///   <item><c>crashes/</c>: the crashes saved by the fuzzer, with their stack trace</item>
///   <item><c>killers/</c>: the inputs that killed a worker, or that did not complete</item>
///   <item><c>logs/</c>, <c>state/</c>: the output of each command, and the files of the workers</item>
/// </list>
/// </remarks>
internal sealed class Campaign
{
    // Saved by the fuzzer in its output folder: the maximum length and the dictionaries to resume from
    private const string FuzzerStateFileName = "fuzzer-state.json";

    private readonly FullPath _output;
    private readonly int _timeoutSeconds;

    private Campaign(FullPath output, int timeoutSeconds)
    {
        _output = output;
        _timeoutSeconds = timeoutSeconds;
    }

    private FullPath SeedsDirectory => _output / "seeds";
    private FullPath CorpusDirectory => _output / "corpus";
    private FullPath MergedCorpusDirectory => _output / "corpus-merged";
    private FullPath FindingsDirectory => _output / "findings";
    private FullPath CrashesDirectory => _output / "crashes";
    private FullPath KillersDirectory => _output / "killers";
    private FullPath LogsDirectory => _output / "logs";
    private FullPath RunningInputsDirectory => _output / "state" / "running";
    private FullPath SuppressedComponentsFile => _output / "state" / "suppressed.txt";

    // The time a replayed input has to complete, twice the one of the fuzzer, as the replays run while the workers use all the cores
    private TimeSpan ReplayTimeout => TimeSpan.FromSeconds(_timeoutSeconds * 2);

    public static async Task<int> RunAsync(CommandLineArguments arguments)
    {
        var campaign = new Campaign(FullPath.FromPath(arguments.GetRequiredString("output")), arguments.GetInt32("timeout", 30));
        var workerCount = arguments.GetInt32("workers", Environment.ProcessorCount);
        var duration = TimeSpan.FromMinutes(arguments.GetInt32("duration", 60));
        var mergeDuration = TimeSpan.FromMinutes(arguments.GetInt32("merge-minutes", 30));
        var minimizeDuration = TimeSpan.FromMinutes(arguments.GetInt32("minimize-minutes", 30));

        foreach (var directory in new[] { campaign.CorpusDirectory, campaign.FindingsDirectory, campaign.KillersDirectory, campaign.LogsDirectory, campaign.RunningInputsDirectory })
        {
            Directory.CreateDirectory(directory);
        }

        if (arguments.GetString("previous-corpus") is { } previousCorpus)
        {
            campaign.ImportPreviousCorpus(FullPath.FromPath(previousCorpus));
        }

        var seedCount = CorpusExtractor.Extract(FullPath.FromPath(arguments.GetRequiredString("tests")), campaign.SeedsDirectory);
        Log($"{seedCount} seeds, {workerCount} workers, fuzzing for {duration}");

        using var fuzzerCompleted = new CancellationTokenSource();
        var triageTask = campaign.TriageKillersAsync(fuzzerCompleted.Token);
        var fuzzerSucceeded = await campaign.RunFuzzerAsync(workerCount, duration).ConfigureAwait(false);
        await fuzzerCompleted.CancelAsync().ConfigureAwait(false);
        await triageTask.ConfigureAwait(false);

        await campaign.MergeCorpusAsync(mergeDuration).ConfigureAwait(false);
        await VerifyFindingsAsync(campaign.FindingsDirectory, campaign.ReplayTimeout).ConfigureAwait(false);
        await campaign.MinimizeFindingsAsync(minimizeDuration).ConfigureAwait(false);
        campaign.PrintSummary();
        return fuzzerSucceeded ? 0 : 1;
    }

    private void ImportPreviousCorpus(FullPath previousCorpus)
    {
        if (!Directory.Exists(previousCorpus))
            return;

        var count = 0;
        foreach (var file in Directory.EnumerateFiles(previousCorpus).Select(FullPath.FromPath))
        {
            if (file.Name is FuzzerStateFileName)
            {
                File.Copy(file, _output / FuzzerStateFileName, overwrite: true);
                continue;
            }

            File.Copy(file, CorpusDirectory / file.Name, overwrite: true);
            count++;
        }

        Log($"{count} inputs in the previous corpus");
    }

    private async Task<bool> RunFuzzerAsync(int workerCount, TimeSpan duration)
    {
        List<string> arguments =
        [
            "run",
            .. GetTargetArguments(),
            .. GetInstrumentationArguments(),
            "--output", _output,
            "--corpus", CorpusDirectory,
            "--crashes", CrashesDirectory,
            "--seeds", SeedsDirectory,
            "--jobs", workerCount.ToString(CultureInfo.InvariantCulture),
            "--max-time", $"{duration.TotalSeconds:F0}s",
            "--keep-going",

            // The inputs go through the parser of Roslyn, which is not instrumented, so the concolic execution cannot relate the branches of the rules to the input
            "--no-auto-concolic",
        ];

        var environment = GetHarnessEnvironment(saveFindings: true);
        environment[FuzzEnvironment.RunningInputsDirectoryVariable] = RunningInputsDirectory;

        // --max-time does not include the instrumentation and the start of the workers
        var logFile = LogsDirectory / "fuzz.log";
        var result = await RunDotnetFuzzAsync(arguments, environment, logFile, duration + TimeSpan.FromMinutes(10)).ConfigureAwait(false);

        // The fuzzer exits with 1 when an input crashes the target
        if (result.ExitCode is 0 or 1)
            return true;

        Log($"The fuzzer failed with exit code {FormatExitCode(result)}, see {logFile}");
        return false;
    }

    /// <summary>
    /// Find the components responsible for the inputs that kill the workers, or that do not complete, while the fuzzer is running.
    /// The fuzzer restarts the workers, which then do not run these components anymore.
    /// </summary>
    private async Task TriageKillersAsync(CancellationToken fuzzerCompleted)
    {
        // The fuzzer can be stopped while there are many inputs to triage
        var deadline = DateTimeOffset.MaxValue;
        var index = 0;
        while (true)
        {
            // Read before looking for the inputs, so the ones saved just before the end of the fuzzer are triaged
            var isLastIteration = fuzzerCompleted.IsCancellationRequested;
            foreach (var runningInput in RunningInput.GetInputsOfDeadProcesses(RunningInputsDirectory))
            {
                if (fuzzerCompleted.IsCancellationRequested && deadline == DateTimeOffset.MaxValue)
                {
                    deadline = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(15);
                }

                if (DateTimeOffset.UtcNow > deadline)
                {
                    Log("No time left to triage the other inputs that killed a worker");
                    return;
                }

                var input = KillersDirectory / $"killer-{index.ToString(CultureInfo.InvariantCulture)}.cs";
                File.Move(runningInput, input, overwrite: true);
                index++;
                await TriageKillerAsync(input).ConfigureAwait(false);
            }

            if (isLastIteration)
                return;

            await Task.Delay(TimeSpan.FromSeconds(5), fuzzerCompleted).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task TriageKillerAsync(FullPath input)
    {
        Log($"A worker died, triaging {input}");
        var finding = await Triage.RunAsync(input, SuppressedComponentsFile, ReplayTimeout, CancellationToken.None).ConfigureAwait(false);
        if (finding is null)
        {
            Log($"{input.Name} does not reproduce the issue without the components that are already disabled");
            return;
        }

        Log($"{input.Name}: {finding.Title} ({finding.Signature})");
        FindingStore.Save(FindingsDirectory, finding, Triage.ReadInput(input));
        if (Components.FindByName(finding.Component) is not null)
        {
            // Do not run the component anymore, so the workers find other issues instead of this one again
            await File.AppendAllLinesAsync(SuppressedComponentsFile, [finding.Component]).ConfigureAwait(false);
        }
    }

    private async Task MergeCorpusAsync(TimeSpan duration)
    {
        // The folder can contain the corpus of a previous session, which is imported in the corpus when it must be used
        if (Directory.Exists(MergedCorpusDirectory))
        {
            Directory.Delete(MergedCorpusDirectory, recursive: true);
        }

        Directory.CreateDirectory(MergedCorpusDirectory);

        Log("Minimizing the corpus");
        List<string> arguments = ["cmin", .. GetTargetArguments(), .. GetInstrumentationArguments(), "--output", MergedCorpusDirectory, CorpusDirectory];
        var result = await RunDotnetFuzzAsync(arguments, GetHarnessEnvironment(saveFindings: true), LogsDirectory / "cmin.log", duration).ConfigureAwait(false);
        if (result.ExitCode is not 0)
        {
            Log($"Cannot minimize the corpus (exit code: {FormatExitCode(result)}), keeping all the inputs");
            foreach (var file in Directory.EnumerateFiles(CorpusDirectory))
            {
                File.Copy(file, MergedCorpusDirectory / Path.GetFileName(file), overwrite: true);
            }
        }

        if (File.Exists(_output / FuzzerStateFileName))
        {
            File.Copy(_output / FuzzerStateFileName, MergedCorpusDirectory / FuzzerStateFileName, overwrite: true);
        }
    }

    /// <summary>
    /// Replay the inputs of the findings in a new process, the smallest first, until one reproduces the finding. A worker runs many inputs in the same process,
    /// so a finding can depend on what the previous inputs left in the process, such as the shared state of Roslyn, and not on the input alone.
    /// The inputs that do not reproduce their finding are renamed, so they are neither minimized nor reported, and a finding without any input left is not reported.
    /// The crashes and the timeouts are already replayed in a new process by <see cref="Triage"/>, and the other kinds are not reported.
    /// </summary>
    public static async Task<int> RunVerifyCommandAsync(CommandLineArguments arguments)
    {
        var findingsDirectory = FullPath.FromPath(arguments.GetRequiredString("findings"));
        var notReproducedCount = await VerifyFindingsAsync(findingsDirectory, TimeSpan.FromSeconds(arguments.GetInt32("timeout", 60))).ConfigureAwait(false);
        return notReproducedCount > 0 ? 1 : 0;
    }

    private static async Task<int> VerifyFindingsAsync(FullPath findingsDirectory, TimeSpan timeout)
    {
        var findingDirectories = Directory.EnumerateDirectories(findingsDirectory)
            .Select(FullPath.FromPath)
            .Where(directory => ReadFindingKind(directory) is FindingKind.AnalyzerException or FindingKind.CodeFixException or FindingKind.CodeFixBreaksCode or FindingKind.CodeFixDoesNotChangeCode or FindingKind.CompilerException)
            .Order()
            .ToList();

        Log($"Replaying the inputs of {findingDirectories.Count} findings in new processes");
        var notReproducedCount = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
        await Parallel.ForEachAsync(findingDirectories, options, async (findingDirectory, cancellationToken) =>
        {
            if (!await VerifyFindingAsync(findingDirectory, timeout, cancellationToken).ConfigureAwait(false))
            {
                Interlocked.Increment(ref notReproducedCount);
            }
        }).ConfigureAwait(false);

        Log($"{notReproducedCount} findings do not reproduce in a new process");
        return notReproducedCount;
    }

    private static async Task<bool> VerifyFindingAsync(FullPath findingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var signature = findingDirectory.Name;
        foreach (var input in FindingStore.GetInputs(findingDirectory).ToList())
        {
            var result = await ChildProcess.RunHarnessAsync(["repro", "--json", input], environment: null, timeout, cancellationToken).ConfigureAwait(false);
            if (GetReproducedSignatures(result.Output).Contains(signature))
                return true;

            Log($"The input {input.Name} of {signature} does not reproduce the finding in a new process");
            FindingStore.MarkNotReproduced(input);
        }

        return false;
    }

    /// <summary>The signatures of the findings printed by <c>repro --json</c>, one JSON object per line.</summary>
    private static HashSet<string> GetReproducedSignatures(string output)
    {
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{', StringComparison.Ordinal))
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.TryGetProperty("finding", out var finding) && finding.TryGetProperty("signature", out var signature) && signature.GetString() is { } value)
                {
                    signatures.Add(value);
                }
            }
            catch (JsonException)
            {
            }
        }

        return signatures;
    }

    /// <summary>
    /// Ask the fuzzer to minimize the smallest input of each finding: the harness throws for this finding only, so the fuzzer considers the input as a crash.
    /// The crashes and the timeouts are not minimized, as each attempt would restart the process, or wait for the timeout.
    /// </summary>
    private async Task MinimizeFindingsAsync(TimeSpan duration)
    {
        var deadline = DateTimeOffset.UtcNow + duration;
        var engine = new AnalysisEngine(ComponentFilter.Create(only: [], suppressed: new HashSet<string>(StringComparer.Ordinal), runCodeFixes: true));
        foreach (var findingDirectory in Directory.EnumerateDirectories(FindingsDirectory).Select(FullPath.FromPath).Order())
        {
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining < TimeSpan.FromSeconds(30))
            {
                Log("No time left to minimize the other findings");
                return;
            }

            var kind = ReadFindingKind(findingDirectory);
            if (kind is null or FindingKind.Crash or FindingKind.Timeout or FindingKind.CompilerTimeout or FindingKind.RoslynException or FindingKind.HarnessException || FindingStore.GetSmallestInput(findingDirectory) is not { } input)
                continue;

            var signature = findingDirectory.Name;
            var minimized = findingDirectory / FindingStore.MinimizedInputFileName;
            var seconds = (int)Math.Min(120, remaining.TotalSeconds);
            List<string> arguments = ["minimize", .. GetTargetArguments(), "--max-time", $"{seconds.ToString(CultureInfo.InvariantCulture)}s", "--output", minimized, input];
            var environment = GetHarnessEnvironment(saveFindings: false);
            environment[FuzzEnvironment.TargetSignatureVariable] = signature;

            Log($"Minimizing {signature}");
            await RunDotnetFuzzAsync(arguments, environment, LogsDirectory / $"minimize-{signature}.log", TimeSpan.FromSeconds(seconds + 120)).ConfigureAwait(false);

            // Make sure the minimized input reproduces the finding in another process
            if (File.Exists(minimized))
            {
                var findings = await engine.RunAsync(Triage.ReadInput(minimized)).ConfigureAwait(false);
                if (findings.FirstOrDefault(finding => finding.Signature == signature) is { } finding)
                {
                    FindingStore.SaveMinimized(findingDirectory, finding);
                }
                else
                {
                    Log($"The minimized input of {signature} does not reproduce the finding");
                    File.Delete(minimized);
                }
            }
        }
    }

    private void PrintSummary()
    {
        var findings = Directory.EnumerateDirectories(FindingsDirectory)
            .Select(FullPath.FromPath)
            .Select(directory => (Directory: directory, Kind: ReadFindingKind(directory)))
            .ToList();

        Log($"{findings.Count} findings, {findings.Count(finding => FindingStore.IsNotReproduced(finding.Directory))} of them do not reproduce in a new process and are not reported");
        foreach (var group in findings.GroupBy(finding => finding.Kind).OrderBy(group => group.Key))
        {
            Log($"  {group.Key}: {group.Count()}");
        }
    }

    private static FindingKind? ReadFindingKind(FullPath findingDirectory)
    {
        var path = findingDirectory / FindingStore.FindingFileName;
        if (!File.Exists(path))
            return null;

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return Enum.TryParse<FindingKind>(document.RootElement.GetProperty("kind").GetString(), ignoreCase: false, out var kind) ? kind : null;
    }

    /// <summary>Run the <c>dotnet fuzz</c> tool of the tool manifest of the repository, which is found from the current directory.</summary>
    private static Task<ChildProcessResult> RunDotnetFuzzAsync(IEnumerable<string> arguments, IReadOnlyDictionary<string, string?> environment, FullPath logFile, TimeSpan timeout)
    {
        return ChildProcess.RunAsync("dotnet", ["fuzz", .. arguments], environment, logFile, timeout, CancellationToken.None);
    }

    private IEnumerable<string> GetTargetArguments()
    {
        return
        [
            "--assembly", typeof(AnalyzerFuzzTargets).Assembly.Location,
            "--target", AnalyzerFuzzTargets.Name,
            "--timeout", $"{_timeoutSeconds.ToString(CultureInfo.InvariantCulture)}s",

            // Roslyn allocates a lot, without keeping the memory, so only the memory limit of the process matters
            "--malloc-limit", "0",
        ];
    }

    // Only the analyzers are instrumented, so the coverage that guides the fuzzer is the one of the rules, not the one of the harness
    private static IEnumerable<string> GetInstrumentationArguments() => ["--exclude", "Meziantou.Analyzer.Fuzz", "--exclude", "Meziantou.Analyzer.Annotations"];

    private Dictionary<string, string?> GetHarnessEnvironment(bool saveFindings)
    {
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FuzzEnvironment.FindingsDirectoryVariable] = saveFindings ? FindingsDirectory : null,
            [FuzzEnvironment.SuppressedComponentsFileVariable] = SuppressedComponentsFile,
        };
    }

    private static string FormatExitCode(ChildProcessResult result) => result.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "(timeout)";

    private static void Log(string message) => Console.WriteLine($"[{DateTimeOffset.UtcNow:HH:mm:ss}] {message}");
}

using Meziantou.FuzzTesting;

namespace Meziantou.Analyzer.Fuzz;

/// <summary>
/// The method the fuzzer calls for each input. The findings are saved instead of being reported to the fuzzer as crashes,
/// so the fuzzer keeps exploring the inputs that produce them. The fuzzer only sees the inputs that kill the process or that do not complete.
/// </summary>
internal static class AnalyzerFuzzTargets
{
    public const string Name = nameof(Analyze);

    // Created on the first input, as dotnet-fuzz also loads this class to list the targets
    private static readonly Lazy<AnalysisEngine> Engine = new(() => new AnalysisEngine(ComponentFilter.Create(only: [], FuzzEnvironment.GetSuppressedComponents(), runCodeFixes: true)));

    [FuzzTarget(MaxLength = 16 * 1024, MemoryLimitMB = 4096, StackSizeKB = 8 * 1024)]
    [FuzzDictionary(nameof(CorpusExtractor.GetDictionaryEntries), MemberType = typeof(CorpusExtractor))]
    public static void Analyze(string source)
    {
        using var runningInput = RunningInput.Create(FuzzEnvironment.RunningInputsDirectory, source);

        var findings = Engine.Value.RunAsync(source).GetAwaiter().GetResult();
        foreach (var finding in findings)
        {
            if (FuzzEnvironment.TargetSignature is { } targetSignature)
            {
                // Report the finding to the fuzzer, so it can minimize the input
                if (finding.Signature == targetSignature)
                    throw new FuzzFindingException(finding);
            }
            else if (FuzzEnvironment.FindingsDirectory is { } findingsDirectory)
            {
                FindingStore.Save(findingsDirectory, finding, source);
            }
        }
    }
}

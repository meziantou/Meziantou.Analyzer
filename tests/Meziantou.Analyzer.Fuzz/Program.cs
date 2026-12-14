using Meziantou.Analyzer.Fuzz;

if (args.Length is 0)
    return PrintUsage();

var arguments = CommandLineArguments.Parse(args.AsSpan(1));
return args[0] switch
{
    "repro" => await ReproCommand.RunAsync(arguments),
    "triage" => await Triage.RunCommandAsync(arguments),
    "verify" => await Campaign.RunVerifyCommandAsync(arguments),
    "corpus" => CorpusExtractor.RunCommand(arguments),
    "campaign" => await Campaign.RunAsync(arguments),
    _ => PrintUsage(),
};

static int PrintUsage()
{
    Console.Error.WriteLine("""
        Usage:
          Meziantou.Analyzer.Fuzz repro [--only <type>[,<type>...]] [--no-fixes] <file|directory>...
              Run the analyzers and the code fixers on the inputs and print the findings
          Meziantou.Analyzer.Fuzz triage --input <file> [--timeout <seconds>]
              Find the rule that crashes the process or does not complete
          Meziantou.Analyzer.Fuzz verify --findings <directory> [--timeout <seconds>]
              Replay the inputs of the findings in new processes, and rename the ones that do not reproduce their finding
          Meziantou.Analyzer.Fuzz corpus --tests <directory> --output <directory>
              Extract the code snippets of the tests to use as the seed corpus
          Meziantou.Analyzer.Fuzz campaign --tests <directory> --output <directory> [--duration <minutes>] [--workers <count>]
                                           [--timeout <seconds>] [--previous-corpus <directory>] [--merge-minutes <minutes>] [--minimize-minutes <minutes>]
              Fuzz with dotnet-fuzz, triage the crashes and minimize the findings (see eng/run.ps1)
        """);
    return 2;
}

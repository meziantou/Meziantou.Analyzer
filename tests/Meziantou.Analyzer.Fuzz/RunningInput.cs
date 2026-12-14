using System.Diagnostics;
using System.Globalization;
using System.Text;
using Meziantou.Framework;

namespace Meziantou.Analyzer.Fuzz;

/// <summary>
/// The input a process of the fuzzer is running, saved as <c>&lt;process id&gt;.input</c> and deleted when the input completes.
/// So the file of a process that does not exist anymore is an input that killed it, or that the fuzzer stopped because it did not complete.
/// The crashes saved by the fuzzer are not enough: it saves a single input per session for all the timeouts, whatever the rule that does not complete.
/// </summary>
internal sealed class RunningInput : IDisposable
{
    private const string Extension = ".input";

    private readonly FullPath _path;

    private RunningInput(FullPath path) => _path = path;

    public static RunningInput? Create(FullPath? directory, string source)
    {
        if (directory is not { } directoryPath)
            return null;

        var path = directoryPath / (Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + Extension);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(source));
        return new RunningInput(path);
    }

    /// <summary>The inputs whose process does not exist anymore, the oldest first.</summary>
    public static IReadOnlyList<FullPath> GetInputsOfDeadProcesses(FullPath directory)
    {
        return
        [
            .. new DirectoryInfo(directory).EnumerateFiles("*" + Extension)
                .Where(file => !IsProcessRunning(int.Parse(Path.GetFileNameWithoutExtension(file.Name), CultureInfo.InvariantCulture)))
                .OrderBy(file => file.LastWriteTimeUtc)
                .Select(file => FullPath.FromPath(file.FullName)),
        ];
    }

    public void Dispose() => File.Delete(_path);

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

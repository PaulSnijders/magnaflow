using System.Globalization;
using MagnaFlow.WorkerController.Infrastructure;

namespace MagnaFlow.WorkerController.Execution;

/// <summary>What a state.yml says. Phase, Attempt and MaxAttempts are for readers (the cockpit);
/// `recover` only needs the process.</summary>
public sealed record RunStateInfo(int Pid, DateTimeOffset Started, string? Phase, int Attempt, int MaxAttempts);

/// <summary>
/// .magnaflow/&lt;id&gt;/state.yml: the worker's own account of a run in flight
/// (docs/specs/concepts/evidence-layout.md#state-yml). It says which process holds the command
/// and where the run is. Written before the claim, rewritten as a whole file at every phase
/// change (beside it, then renamed, so a reader never sees half a file), and deleted when the
/// worker itself moves the command out of `running`. Writing or deleting it never fails a run:
/// a failure is one line through <paramref name="warn"/>.
/// </summary>
public sealed class RunState(string evidenceDirectory, int pid, DateTimeOffset started, int maxAttempts, Action<string> warn)
{
    public const string FileName = "state.yml";

    /// <summary>Two start times this close are the same process (the PID-reuse guard of
    /// mf-watch's lock file and mf-run's PID file).</summary>
    public static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);

    public static string FilePath(string evidenceDirectory) => Path.Combine(evidenceDirectory, FileName);

    public void Write(string phase, int attempt)
    {
        try
        {
            Directory.CreateDirectory(evidenceDirectory);
            var content =
                $"pid: {pid.ToString(CultureInfo.InvariantCulture)}\n" +
                $"started: {started.UtcDateTime.ToString("o", CultureInfo.InvariantCulture)}\n" +
                $"phase: {phase}\n" +
                $"attempt: {attempt.ToString(CultureInfo.InvariantCulture)}\n" +
                $"max_attempts: {maxAttempts.ToString(CultureInfo.InvariantCulture)}\n" +
                $"phase_since: {DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}\n";
            var path = FilePath(evidenceDirectory);
            var beside = path + ".tmp";
            File.WriteAllText(beside, content);
            File.Move(beside, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"could not write {FileName} ({phase}): {ex.Message}");
        }
    }

    public void Delete() => Delete(evidenceDirectory, warn);

    public static void Delete(string evidenceDirectory, Action<string> warn)
    {
        try
        {
            File.Delete(FilePath(evidenceDirectory));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn($"could not delete {FileName}: {ex.Message}");
        }
    }

    /// <summary>Exists is false without a file. Info is null when the file is there but does not
    /// name a process (no usable `pid` or `started`): that proves nothing.</summary>
    public static (bool Exists, RunStateInfo? Info) Read(string evidenceDirectory)
    {
        var path = FilePath(evidenceDirectory);
        string[] lines;
        try
        {
            if (!File.Exists(path))
                return (false, null);
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (true, null);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            var value = line[(colon + 1)..];
            var comment = value.IndexOf(" #", StringComparison.Ordinal);
            if (comment >= 0)
                value = value[..comment];
            values[line[..colon].Trim()] = value.Trim().Trim('"', '\'');
        }

        if (!values.TryGetValue("pid", out var pidText)
            || !int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
            || !values.TryGetValue("started", out var startedText)
            || !DateTimeOffset.TryParse(startedText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var started))
            return (true, null);

        int Number(string key) =>
            values.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        return (true, new RunStateInfo(pid, started, values.GetValueOrDefault("phase"), Number("attempt"), Number("max_attempts")));
    }

    /// <summary>A worker is live when a process with its PID exists and that process started when
    /// the file says it did. A PID that was handed to another process since is not live.</summary>
    public static bool IsLive(RunStateInfo info, IProcessProbe probe) =>
        probe.StartTimeUtc(info.Pid) is { } actual && (actual - info.Started).Duration() <= StartTimeTolerance;
}

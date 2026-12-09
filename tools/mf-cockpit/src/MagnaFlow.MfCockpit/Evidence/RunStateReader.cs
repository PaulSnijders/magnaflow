using System.Globalization;
using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Evidence;

/// <summary>Who holds a `running` command, as this machine can tell
/// (docs/specs/concepts/evidence-layout.md#state-yml).</summary>
public enum RunHolder
{
    /// <summary>state.yml names a process that exists and started when the file says.</summary>
    Live,
    /// <summary>state.yml is there, its worker is not: a worker here claimed the run and is gone.</summary>
    Interrupted,
    /// <summary>No state.yml (or one that names no process): run by hand, on another machine, or
    /// by a worker from before the file existed. Proves nothing.</summary>
    Unclaimed,
}

public sealed record RunStateInfo(RunHolder Holder, int? Pid, string? Phase, int Attempt, int MaxAttempts, DateTimeOffset? PhaseSince)
{
    public static readonly RunStateInfo Unclaimed = new(RunHolder.Unclaimed, null, null, 0, 0, null);
}

/// <summary>
/// Reads .magnaflow/&lt;id&gt;/state.yml, the worker's own account of a run in flight
/// (MagnaFlow.WorkerController.Execution.RunState writes it; the parse here mirrors its reader,
/// duplicated rather than referenced). Read-only, and never an error: a file that cannot be read
/// or names no process counts as unclaimed.
/// </summary>
public static class RunStateReader
{
    public const string FileName = "state.yml";

    public static RunStateInfo Read(string projectRoot, string id, IProcessProbe probe)
    {
        var path = Path.Combine(EvidenceReader.EvidenceDirectory(projectRoot, id), FileName);
        string[] lines;
        try
        {
            if (!File.Exists(path))
                return RunStateInfo.Unclaimed;
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return RunStateInfo.Unclaimed;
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
            || Time("started") is not { } started)
            return RunStateInfo.Unclaimed;

        var live = probe.StartTimeUtc(pid) is { } actual && ProcessIdentity.IsSame(actual, started);
        var phase = values.GetValueOrDefault("phase");
        return new RunStateInfo(live ? RunHolder.Live : RunHolder.Interrupted, pid,
            string.IsNullOrWhiteSpace(phase) ? null : phase, Number("attempt"), Number("max_attempts"), Time("phase_since"));

        int Number(string key) =>
            values.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

        DateTimeOffset? Time(string key) =>
            values.TryGetValue(key, out var text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
    }
}

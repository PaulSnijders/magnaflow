using System.Diagnostics;

namespace MagnaFlow.MfCockpit.Infrastructure;

/// <summary>
/// The seam to the OS process table: is there a process with this PID, and when did it start.
/// Behind it so the liveness of a worker (Evidence/RunStateReader.cs) and of a watcher
/// (Watch/WindowsWatchControl.cs) is testable without real PIDs. Same role as the worker's own
/// IProcessProbe; duplicated rather than referenced (no library coupling between tools).
/// A lookup, never a spawn.
/// </summary>
public interface IProcessProbe
{
    /// <summary>The OS start time (UTC) of the process with this PID, or null when no such
    /// process exists (or it cannot be asked, which proves nothing about it being ours).</summary>
    DateTimeOffset? StartTimeUtc(int pid);
}

/// <summary>GetProcessById plus StartTime: on Linux .NET reads it from /proc/&lt;pid&gt;/stat, on
/// Windows from the process handle.</summary>
public sealed class SystemProcessProbe : IProcessProbe
{
    public DateTimeOffset? StartTimeUtc(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null; // no such process, or it exited between the lookup and the read
        }
    }
}

/// <summary>The PID-reuse guard the cockpit applies to every recorded PID (mf-watch's lock file,
/// a worker's state.yml): a PID alone proves nothing, because the OS hands it out again. The
/// process is the recorded one only when it started when the file says it did.</summary>
public static class ProcessIdentity
{
    public static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);

    public static bool IsSame(DateTimeOffset actualStartUtc, DateTimeOffset recordedStartUtc) =>
        (actualStartUtc - recordedStartUtc).Duration() <= StartTimeTolerance;
}

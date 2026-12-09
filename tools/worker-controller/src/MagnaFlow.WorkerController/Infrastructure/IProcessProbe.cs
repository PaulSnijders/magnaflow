using System.Diagnostics;

namespace MagnaFlow.WorkerController.Infrastructure;

/// <summary>
/// The seam to the OS process table, so the liveness check behind `mf-worker recover` is testable
/// without real PIDs (docs/specs/concepts/evidence-layout.md#state-yml).
/// </summary>
public interface IProcessProbe
{
    /// <summary>The OS start time (UTC) of the process with this PID, or null when no such
    /// process exists (or it cannot be asked, which proves nothing about it being ours).</summary>
    DateTimeOffset? StartTimeUtc(int pid);
}

/// <summary>Same lookup as mf-run's PidFile guard: GetProcessById plus StartTime. On Linux .NET
/// reads the start time from /proc/&lt;pid&gt;/stat, on Windows from the process handle.</summary>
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

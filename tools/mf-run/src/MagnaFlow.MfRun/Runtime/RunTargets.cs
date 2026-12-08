using MagnaFlow.MfRun.Config;

namespace MagnaFlow.MfRun.Runtime;

/// <summary>Which services a verb acts on. No name means every `run.services` entry except the
/// `keep_running` ones, and never the stable instance; the name `stable` means the stable instance
/// alone, when configured (docs/specs/run/mf-run.md "Usage", #keep-running).</summary>
public static class RunTargets
{
    /// <summary>Null targets with an error for an unknown service name (exit 2).
    /// <paramref name="includeKeepRunning"/> is for the nameless `status`, which lists every service
    /// but judges only the ones "all" covers (<see cref="StatusExitCode"/>).</summary>
    public static (IReadOnlyList<ServiceConfig>? Targets, string? Error) Select(
        RunConfig config, string? serviceName, string projectRoot, bool includeKeepRunning = false)
    {
        if (serviceName is null)
            return (includeKeepRunning ? config.Services : config.Services.Where(s => !s.KeepRunning).ToList(), null);

        if (serviceName == StableConfig.ServiceName && config.Stable is not null)
            return ([config.Stable.ToService(projectRoot)], null);

        var match = config.Services.FirstOrDefault(s => s.Name == serviceName);
        return match is null
            ? (null, $"unknown service '{serviceName}'")
            : ([match], null);
    }

    /// <summary>Exit code of `status` over the service entries (stable's entry is judged by the
    /// caller). Without a name, keep_running entries are informational; by name, the one entry counts.</summary>
    public static int StatusExitCode(IEnumerable<ServiceStatusEntry> statuses, bool named) =>
        statuses.Where(s => named || s.KeepRunning != true).All(s => s.Running) ? 0 : 1;
}

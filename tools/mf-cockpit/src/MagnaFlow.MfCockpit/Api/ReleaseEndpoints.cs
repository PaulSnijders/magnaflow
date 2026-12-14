using MagnaFlow.MfCockpit.Actions;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Evidence;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Release;
using MagnaFlow.MfCockpit.Watch;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>
/// GET /api/projects/{name}/release (docs/specs/concepts/release.md#endpoint): the `release:` chain
/// with each environment's health and each step's state, for the dashboard's release card and for a
/// project's own app. It decides nothing: no check of commits, health or order. Starting a step is
/// the actions run endpoint; there is no release write endpoint. The health probe runs here and
/// nowhere else, so GET /api/projects stays probe-free.
/// </summary>
public static class ReleaseEndpoints
{
    public static void MapReleaseApi(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/projects/{name}/release", async (string name, ProjectRegistry registry, IWatchControl watchControl,
            IHealthProbe probe, CancellationToken ct) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();

            var release = ReleaseConfigReader.Read(project.Path);
            if (!release.Configured)
                return Results.Ok(new { configured = false });

            // The same check that disables Run on the Actions card and refuses the run request (409).
            var watcherTask = watchControl.IsRunningAsync(project.Path, ct);
            var healthTasks = release.Environments
                .Select(async e => e.Error is null ? await probe.ProbeAsync(e.Url!, ct) : null)
                .ToList();
            await Task.WhenAll(healthTasks);
            var watcher = await watcherTask;

            var environments = release.Environments.Select((e, i) =>
            {
                var h = healthTasks[i].Result;
                return new ReleaseEnvironmentDto(e.Name, e.Label, e.Url, e.Link, e.Error,
                    h is null ? null : new ReleaseHealthDto(h.Reachable, h.Status, h.Reason, h.Body));
            }).ToList();

            var steps = release.Steps.Select(s => s.Error is not null
                ? new ReleaseStepDto(s.Action, s.Label, s.From, s.To, s.Confirm, s.Error, false, null, null)
                : StepState(project.Path, s)).ToList();

            return Results.Ok(new ReleaseDto(true, release.Error, watcher, steps.Any(s => s.Error is null && s.Pending),
                environments, steps));
        });
    }

    private static ReleaseStepDto StepState(string projectRoot, ReleaseStep step)
    {
        var action = step.Action!;
        var pending = ActionsFileLite.IsPending(projectRoot, action);
        var last = ActionsFileLite.LoadLast(projectRoot, action);
        var tail = TailReader.Read(ActionsFileLite.LogPath(projectRoot, action), ActionsEndpoints.LogTailLines);
        return new ReleaseStepDto(step.Action, step.Label, step.From, step.To, step.Confirm, null, pending,
            last?.RunAt is null ? null : new ReleaseLastDto(last.RunAt, last.Trigger, last.Result, last.DurationSeconds),
            ReleaseLastLine.From(tail.Lines, pending));
    }
}

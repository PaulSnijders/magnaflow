using MagnaFlow.MfCockpit.Actions;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Watch;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>
/// The index page's spec kit card (docs/specs/cockpit/index.md#kit): which projects run an old
/// kit, and Update all, which requests each project's own `kit-update` action through the same
/// request write as the Actions card's Run (<see cref="ActionRequest"/>). The cockpit never runs an
/// update itself and never edits actions.yml.
/// </summary>
public static class KitEndpoints
{
    public const string Action = "kit-update";

    public static void MapKitApi(this IEndpointRouteBuilder app)
    {
        // File I/O only, like GET /api/projects: no git, no mf-run, no systemctl. "watcher" is the
        // lock file's presence, as in the projects table.
        app.MapGet("/api/kit", (ProjectRegistry registry, NewProjectConfig newProject) =>
        {
            var latest = KitVersion.Latest(newProject.SpecKit);
            var rows = new List<KitProjectDto>();
            foreach (var p in registry.All)
            {
                if (!Directory.Exists(p.Path))
                    continue;
                var version = KitVersion.Installed(p.Path);
                var action = ActionRequest.Known(p.Path, Action) is not null;
                if (version is null && !action)
                    continue;
                var last = action ? ActionsFileLite.LoadLast(p.Path, Action) : null;
                rows.Add(new KitProjectDto(
                    p.Name, version, KitVersion.IsBehind(version, latest), action,
                    File.Exists(MfWatchLockFile.PathFor(p.Path)),
                    action && ActionsFileLite.IsPending(p.Path, Action),
                    last?.RunAt is null ? null : new KitLastDto(last.RunAt, last.Result)));
            }
            return Results.Ok(new KitDto(latest, rows));
        });

        // Never a 409 as a whole: one project's refusal does not stop the others.
        app.MapPost("/api/kit/update", async (ProjectRegistry registry, IWatchControl watchControl) =>
        {
            var requested = new List<string>();
            var skipped = new List<KitSkippedDto>();
            foreach (var p in registry.All)
            {
                if (!Directory.Exists(p.Path))
                {
                    skipped.Add(new KitSkippedDto(p.Name, "path missing"));
                    continue;
                }
                var result = await ActionRequest.TryRequestAsync(p.Path, Action, watchControl);
                switch (result.Outcome)
                {
                    case ActionRequestOutcome.Requested: requested.Add(p.Name); break;
                    case ActionRequestOutcome.UnknownAction: skipped.Add(new KitSkippedDto(p.Name, "no kit-update action")); break;
                    case ActionRequestOutcome.NoWatcher: skipped.Add(new KitSkippedDto(p.Name, "no watcher runs")); break;
                    case ActionRequestOutcome.AlreadyQueued: skipped.Add(new KitSkippedDto(p.Name, "already queued")); break;
                    default: skipped.Add(new KitSkippedDto(p.Name, result.Error ?? "I/O error")); break;
                }
            }
            return Results.Ok(new KitUpdateDto(requested, skipped));
        });
    }
}

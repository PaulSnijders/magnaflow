using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Evidence;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Prompts;
using MagnaFlow.MfCockpit.Watch;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>The lane table, a command's full drill-down, and the cockpit's only two writes
/// (ontwerp-v0.1.md "API" + "Invariant: buttons, not an actor").</summary>
public static class CommandsEndpoints
{
    public static void MapCommandsApi(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/projects/{name}/commands", (string name, ProjectRegistry registry, IClock clock, IProcessProbe probe) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            var items = LaneScanner.Scan(project.Path);
            return Results.Ok(items.Select(i => ToSummary(project.Path, i, clock, probe)).ToList());
        });

        app.MapGet("/api/projects/{name}/commands/{id}", (string name, string id, ProjectRegistry registry, IClock clock, IProcessProbe probe) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            var item = LaneScanner.Scan(project.Path).FirstOrDefault(i => i.Id == id);
            if (item is null)
                return Results.NotFound();
            return Results.Ok(ToDetail(project.Path, item, clock, probe));
        });

        app.MapPost("/api/projects/{name}/commands", async (string name, CreateDraftRequest request, ProjectRegistry registry, DraftWriter writer) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();

            try
            {
                var result = await writer.CreateDraftAsync(project.Path, request.Title, request.Body ?? "", request.Group, request.Specs);
                return Results.Ok(new CreateDraftResponse(result.Id, result.FilePath));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (GitException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/projects/{name}/commands/{id}/ready", async (string name, string id, ProjectRegistry registry, DraftWriter writer,
            ICockpitLog log) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();

            try
            {
                var outcome = await writer.FlipToReadyAsync(project.Path, id);
                if (outcome == DraftWriter.ReadyOutcome.Ok)
                {
                    // Wake a running watcher so it picks the command up at once (command.md#header).
                    // A failed wake is logged and never fails the flip, which is already committed.
                    try
                    {
                        MfWatchWakeFile.Write(project.Path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        log.Append($"ready {id}: could not write the wake file: {ex.Message}");
                    }
                }
                return outcome switch
                {
                    DraftWriter.ReadyOutcome.Ok => Results.Ok(new { id, status = "ready" }),
                    DraftWriter.ReadyOutcome.NotFound => Results.NotFound(),
                    DraftWriter.ReadyOutcome.WrongStatus => Results.Conflict(new { error = $"'{id}' is not in draft status" }),
                    _ => Results.Problem("unexpected outcome"),
                };
            }
            catch (GitException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Reset to ready (docs/specs/cockpit/command.md#run-line): the cockpit writes no status
        // and makes no commit here. It asks the worker, which is the one place that decides
        // whether setting an interrupted run back is safe (docs/specs/worker/recover.md), and
        // shows what the worker said. It spawns only for what it sees as an interrupted run
        // itself, so a press on a stale page cannot start a worker for nothing.
        app.MapPost("/api/projects/{name}/commands/{id}/recover", async (string name, string id, ProjectRegistry registry,
            WorkerClientConfig worker, IProcessRunner runner, IProcessProbe probe, ICockpitLog log) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            var item = LaneScanner.Scan(project.Path).FirstOrDefault(i => i.Id == id);
            if (item is null)
                return Results.NotFound();

            if (item.Cmd?.Status != CmdStatus.Running)
                return Results.Conflict(new { error = $"'{id}' is {item.Cmd?.Status.ToYaml() ?? "malformed"}, not running" });
            var state = EvidenceReader.RunState(project.Path, id, probe);
            if (state.Holder == RunHolder.Live)
                return Results.Conflict(new { error = $"'{id}' is still running (pid {state.Pid})" });
            if (state.Holder == RunHolder.Unclaimed)
                return Results.Conflict(new { error = $"'{id}' was not claimed by a worker on this machine" });

            var result = await runner.RunExecutableAsync(worker.Command, ["recover", "--project", project.Path, id], project.Path,
                timeout: worker.Timeout);
            var output = string.Join('\n', new[] { result.StdOut.TrimEnd(), result.StdErr.TrimEnd() }.Where(t => t.Length > 0));
            if (result.TimedOut)
                output = string.Join('\n', new[] { output, $"timed out after {worker.Timeout.TotalMinutes:0} minutes" }.Where(t => t.Length > 0));

            if (result.Succeeded)
            {
                // The command is `ready` again: wake a running watcher, as the ready endpoint does.
                try
                {
                    MfWatchWakeFile.Write(project.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Append($"recover {id}: could not write the wake file: {ex.Message}");
                }
            }

            // The worker's own wording for the one refusal the page links to the changes page for.
            var dirtyTree = result.ExitCode == 3 && output.Contains("the working tree has changes", StringComparison.Ordinal);
            return Results.Ok(new RecoverResponse(result.ExitCode, output, result.TimedOut, dirtyTree));
        });

        app.MapPost("/api/projects/{name}/commands/{id}/follow-up", async (string name, string id, FollowUpRequest request, ProjectRegistry registry, DraftWriter writer) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();

            // The endpoint enforces what the card shows: a follow-up only continues a finished
            // command (done or aborted). An unknown parent falls through to the writer's 409.
            var parent = LaneScanner.Scan(project.Path).FirstOrDefault(i => i.Id == id);
            if (parent?.Cmd is { } parentCmd && parentCmd.Status is not (CmdStatus.Done or CmdStatus.Aborted))
            {
                return Results.Conflict(new
                {
                    error = $"'{id}' is {parentCmd.Status.ToYaml()} — a follow-up can only be created for a done or aborted command",
                });
            }

            try
            {
                var (outcome, result) = await writer.CreateFollowUpAsync(project.Path, id, request.Feedback, request.Slug);
                return outcome switch
                {
                    DraftWriter.FollowUpOutcome.Ok => Results.Ok(new FollowUpResponse(result!.Id, result.FilePath, result.ResumeSet, result.Warning)),
                    DraftWriter.FollowUpOutcome.ParentNotFound => Results.Conflict(new { error = $"'{id}' is not a known command — cannot create a follow-up" }),
                    DraftWriter.FollowUpOutcome.SuffixesExhausted => Results.Conflict(new { error = $"no free follow-up letter left for '{id}' (B..Z all taken)" }),
                    _ => Results.Problem("unexpected outcome"),
                };
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (GitException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });
    }

    private static CommandSummaryDto ToSummary(string projectRoot, LaneItem item, IClock clock, IProcessProbe probe)
    {
        var running = item.Cmd?.Status == CmdStatus.Running;
        RunHolder? holder = running ? EvidenceReader.RunState(projectRoot, item.Id, probe).Holder : null;
        return new(
        item.Id,
        item.Cmd?.Title ?? item.Id,
        item.Cmd?.Status.ToYaml() ?? "malformed",
        item.Cmd?.Attempts ?? 0,
        item.Cmd?.MaxAttempts,
        item.Cmd?.Branch,
        item.Cmd?.Group,
        item.PlnPath is not null,
        item.QaPath is not null,
        item.RstPath is not null,
        item.IsMalformed,
        item.Error,
        item.BaseNumber,
        item.IsFollowUp,
        item.Summary,
        EvidenceReader.DurationSeconds(projectRoot, item.Id, running, clock, interrupted: holder == RunHolder.Interrupted),
        holder?.ToString().ToLowerInvariant());
    }

    /// <summary>The run line's data, for a `running` command only. The last step is read only
    /// while a live worker is in a phase where the agent works.</summary>
    private static RunLineDto? ToRunLine(string projectRoot, LaneItem item, CommandEvidence evidence, IClock clock, IProcessProbe probe)
    {
        if (item.Cmd?.Status != CmdStatus.Running)
            return null;
        var state = EvidenceReader.RunState(projectRoot, item.Id, probe);
        var lastStep = state.Holder == RunHolder.Live && state.Phase is "plan" or "agent"
            ? EvidenceReader.LastStep(evidence.ClaudeLog.Lines, projectRoot)
            : null;
        return new RunLineDto(state.Holder.ToString().ToLowerInvariant(), state.Pid, state.Phase, state.Attempt, state.MaxAttempts,
            state.PhaseSince, EvidenceReader.LastActivityUtc(projectRoot, item.Id), lastStep, clock.UtcNow);
    }

    private static CommandDetailDto ToDetail(string projectRoot, LaneItem item, IClock clock, IProcessProbe probe)
    {
        var evidence = EvidenceReader.Read(projectRoot, item.Id);
        return new CommandDetailDto(
            item.Id,
            item.Cmd?.Title ?? item.Id,
            item.Cmd?.Status.ToYaml() ?? "malformed",
            item.Cmd?.Attempts ?? 0,
            item.Cmd?.MaxAttempts,
            item.Cmd?.Branch,
            item.Cmd?.Base,
            item.Cmd?.Group,
            item.Cmd?.Specs ?? [],
            item.Cmd?.Created,
            item.IsMalformed,
            item.Error,
            CmdBody(item),
            LaneFile(item.PlnPath),
            LaneFile(item.QaPath),
            LaneFile(item.RstPath),
            ToLogTail(evidence.ClaudeLog),
            ToLogTail(evidence.BuildLog),
            ToLogTail(evidence.TestLog),
            evidence.SessionId,
            item.Summary,
            ToRunLine(projectRoot, item, evidence, clock, probe));
    }

    // The cmd file's frontmatter is already surfaced as structured fields (title/status/attempts/
    // branch/...) above; rendering it again as literal markdown text would just show a "---"
    // block. Show the body only — falling back to the raw file when parsing failed, so a
    // malformed cmd is still fully visible for diagnosis.
    private static LaneFileDto CmdBody(LaneItem item) =>
        item.Cmd is { } cmd ? new LaneFileDto(true, cmd.Body) : LaneFile(item.FilePath);

    private static LaneFileDto LaneFile(string? path) =>
        path is not null && File.Exists(path) ? new LaneFileDto(true, File.ReadAllText(path)) : new LaneFileDto(false, null);

    private static LogTailDto ToLogTail(TailResult r) => new(r.Lines, r.Truncated, r.Exists);
}

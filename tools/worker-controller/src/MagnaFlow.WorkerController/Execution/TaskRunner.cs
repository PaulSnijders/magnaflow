using System.Runtime.InteropServices;
using MagnaFlow.WorkerController.Actions;
using MagnaFlow.WorkerController.Agents;
using MagnaFlow.WorkerController.Config;
using MagnaFlow.WorkerController.Infrastructure;
using MagnaFlow.WorkerController.Prompts;

namespace MagnaFlow.WorkerController.Execution;

/// <summary>
/// Carries agent-session continuity between consecutive commands in one controller invocation
/// (v0.1 FR-013). Deliberately in-memory only: a new invocation always starts fresh sessions
/// unless a command's own recorded session applies (self-resume, spec FR-013).
/// </summary>
public sealed class AgentSessionState
{
    public string? SessionId { get; set; }
    public string? Group { get; set; }
}

/// <summary>
/// The execution loop for one command (spec User Stories 1-3), following the two-plane commit
/// model: bookkeeping (docs/prompts/ — cmd/pln/qa/rst) commits on the invoking branch; the
/// agent's code work commits on the command's work branch (spec FR-004, tools/mf-spec/system.md).
/// Every run first runs a plan phase — a separate agent invocation, still on the invoking
/// branch, since it only reads/writes bookkeeping files — that gates whether execution (which
/// does need the work branch) proceeds this run or the command pauses at `questions` instead
/// (spec FR-008-FR-011a). Class kept as "TaskRunner" (not renamed) per plan.md's structure
/// decision: it orchestrates a command's run, not a single "task" concept, but renaming the
/// class itself was not required for the vocabulary migration.
/// </summary>
public sealed partial class TaskRunner(
    ProjectConfig config,
    IGitClient git,
    IAgentRunner agent,
    IProcessRunner processes,
    string projectRoot,
    Action<string> info,
    Action<string>? errorSink = null,
    bool? isWindows = null,
    IProcessProbe? processProbe = null)
{
    private readonly bool _isWindows = isWindows ?? RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private readonly IProcessProbe _probe = processProbe ?? new SystemProcessProbe();

    /// <summary>Diagnostics that must not scroll past in grey: stderr, like the CLI's own.</summary>
    private readonly Action<string> error = errorSink ?? (m => Console.Error.WriteLine($"mf-worker: {m}"));

    public async Task<int> RunAsync(ScannedCommand scanned, AgentSessionState session)
    {
        // --- Preconditions, in contract order; no mutation before all pass (contracts/cli.md) ---
        if (scanned.IsMalformed)
        {
            info($"[{scanned.Id}] malformed: {scanned.Error}");
            return ExitCodes.UsageError;
        }
        var cmd = scanned.Cmd!;

        if (!await git.IsAvailableAsync())
        {
            info("git is not available on this machine");
            return ExitCodes.EnvironmentError;
        }
        if (!await agent.IsAvailableAsync(projectRoot))
        {
            info($"agent '{config.AgentCommand}' is not available; install/authenticate it or set agent.command in .magnaflow/config.yml");
            return ExitCodes.EnvironmentError;
        }
        if (!await git.IsWorkingTreeCleanAsync())
        {
            info("working tree has uncommitted changes; commit or stash them first (command stays ready)");
            return ExitCodes.PreconditionRefused;
        }

        // Never orchestrate from a command's work branch: its bookkeeping is a frozen snapshot
        // from mid-run, so the queue would be misread and command state would be written onto
        // the work branch (v0.1 FR-006a, unchanged).
        var invokingBranch = await git.GetCurrentBranchAsync();
        var workBranchOwner = PromptScanner.Scan(projectRoot)
            .FirstOrDefault(c => c.Cmd?.Branch is not null && c.Cmd.Branch == invokingBranch);
        if (workBranchOwner is not null)
        {
            var home = await git.GetDefaultBranchAsync() ?? "<your orchestration branch>";
            info($"refused: you are on '{invokingBranch}', the work branch of command {workBranchOwner.Id}.");
            info($"Command state on a work branch is a frozen mid-run snapshot — running from here would misread the queue and pollute the branch with orchestration commits.");
            info($"Switch back first:  git checkout {home}");
            return ExitCodes.PreconditionRefused;
        }

        if (cmd.Status != CmdStatus.Ready)
        {
            info(cmd.Status == CmdStatus.Running
                ? $"[{cmd.Id}] is marked running — a previous run may have been interrupted; inspect the command and reset status to ready manually if appropriate"
                : $"[{cmd.Id}] has status '{cmd.Status.ToYaml()}', only ready commands can run"
                  + (cmd.Status == CmdStatus.Questions ? " — answer its questions file and set status back to ready first" : ""));
            return ExitCodes.PreconditionRefused;
        }
        var missingSpecs = PromptBuilder.FindMissingSpecs(cmd, projectRoot);
        if (missingSpecs.Count > 0)
        {
            info($"[{cmd.Id}] linked spec file(s) not found: {string.Join(", ", missingSpecs)}");
            return ExitCodes.UsageError;
        }
        string? explicitResumeSession = null;
        if (cmd.Resume is not null)
        {
            var (resolved, resumeError) = ResumeResolver.Resolve(cmd.Resume, projectRoot);
            if (resumeError is not null)
            {
                info($"[{cmd.Id}] {resumeError}");
                return ExitCodes.UsageError;
            }
            explicitResumeSession = resolved;
        }

        string? baseBranch = null;
        if (cmd.Branch is not null && !await git.BranchExistsAsync(cmd.Branch))
        {
            baseBranch = cmd.Base ?? await git.GetDefaultBranchAsync();
            if (baseBranch is null)
            {
                info($"[{cmd.Id}] no base branch: set 'base:' in the command or create a main/master branch");
                return ExitCodes.UsageError;
            }
            if (!await git.BranchExistsAsync(baseBranch))
            {
                info($"[{cmd.Id}] base branch '{baseBranch}' does not exist");
                return ExitCodes.UsageError;
            }
        }

        if (!TryResolveAfterRunHook(cmd.Id, out var afterRunHook))
            return ExitCodes.UsageError;

        // --- Execution: from here on, state changes are committed (constitution III) ---
        var started = DateTimeOffset.Now;
        var cmdPathRelative = RelPath(cmd.FilePath);
        var workCommitMessage = $"command {cmd.Id}: {cmd.Title}";
        var evidenceDirectory = CmdFile.EvidenceDirectory(projectRoot, cmd.Id);
        var evidenceDirRelative = RelPath(evidenceDirectory);
        var ctx = new RunContext(cmd, invokingBranch, await git.GetRemoteAsync(), afterRunHook, evidenceDirectory, evidenceDirRelative);

        // Setting `ready` on an exhausted command is the human's "try again": a fresh attempt
        // budget, and a fresh rst (the old one stays in git history). Only an exhausted count
        // marks a re-run — a resume from questions always has attempts left, so it keeps counting.
        var maxAttempts = Math.Max(1, cmd.MaxAttempts ?? config.MaxAttempts);
        var rerun = cmd.Attempts >= maxAttempts;
        var attemptsUsed = rerun ? 0 : cmd.Attempts;

        info($"[{cmd.Id}] {cmd.Title} — starting");

        // state.yml (evidence-layout.md#state-yml): this process and where the run is. Written
        // before the claim, so a command that is `running` in git has one on this machine.
        var state = new RunState(evidenceDirectory, Environment.ProcessId,
            _probe.StartTimeUtc(Environment.ProcessId) ?? DateTimeOffset.UtcNow, maxAttempts,
            m => info($"[{cmd.Id}] {m}"));
        state.Write("plan", 0);

        // The claim is all or nothing (worker-run.md "The run", step 1): keep the exact bytes it
        // is about to change, so a failed stage or commit can put the tree back as it was and the
        // command stays `ready` — an uncommitted `running` would block every later pull.
        var cmdBytesBefore = File.ReadAllBytes(cmd.FilePath);
        var rstBytesBefore = rerun && File.Exists(cmd.RstPath) ? File.ReadAllBytes(cmd.RstPath) : null;
        try
        {
            cmd.WriteStatus(CmdStatus.Running);
            if (rerun)
            {
                info($"[{cmd.Id}] re-run after an earlier abort: attempts reset ({cmd.Attempts}/{maxAttempts} were used)");
                cmd.WriteAttempts(0);
            }
            await git.StagePathAsync(cmdPathRelative);
            if (rstBytesBefore is not null)
            {
                File.Delete(cmd.RstPath);
                await git.StagePathAsync(RelPath(cmd.RstPath)); // stages the deletion in the claim commit
            }
            await git.CommitAsync($"mf-worker: {cmd.Id} -> running");
        }
        catch (GitException)
        {
            await RollBackClaimAsync(cmd, cmdPathRelative, cmdBytesBefore,
                rstBytesBefore is null ? null : RelPath(cmd.RstPath), rstBytesBefore);
            state.Delete(); // nothing was claimed
            throw; // CommandInfrastructure prints git's message and exits 4
        }

        // A branchless run lands as a single commit: this claim commit is amended at the end to
        // carry the work as well (tools/mf-spec/system.md "Branches"). Remember what it was, so the
        // amend can prove it is still the commit it is about to rewrite. In branch mode the two
        // planes are genuinely separate commits, so there is nothing to fold.
        var claimCommit = cmd.Branch is null ? await git.GetHeadCommitAsync() : null;

        // The start point of path-scoped checks (worker-run.md step 5): the claim commit, in both
        // modes. Everything that differs from it at check time — this run's commits, uncommitted
        // and untracked files — is "touched". Only asked when some command has `paths:`.
        var startPoint = config.HasPathScopedCommands ? claimCommit ?? await git.GetHeadCommitAsync() : null;
        async Task<TouchedPaths?> TouchedAsync() => startPoint is null
            ? null
            : TouchedPaths.From(await git.GetTouchedPathsAsync(startPoint), cmd, projectRoot);
        string? ChecksSection(TouchedPaths? touched) =>
            touched is null ? null : PromptBuilder.BuildChecksSection(config.BuildCommands, config.TestCommands, touched);

        // Session continuity, in order of precedence (spec FR-013 amends v0.1 FR-013a):
        // 1. explicit resume: (raw session ID or another command's recorded session)
        // 2. same group as the immediately preceding command in this invocation (v0.1 FR-013)
        // 3. this command's own recorded session from a previous paused run (self-resume, NEW)
        string? resumeSession;
        if (explicitResumeSession is not null)
        {
            resumeSession = explicitResumeSession;
            info($"[{cmd.Id}] resuming agent session {(cmd.Resume != explicitResumeSession ? $"recorded by {cmd.Resume}" : explicitResumeSession)}");
        }
        else if (!cmd.FreshSession && cmd.Group is not null && cmd.Group == session.Group)
        {
            resumeSession = session.SessionId;
        }
        else
        {
            resumeSession = SessionEvidence.ReadSessionId(evidenceDirectory);
            if (resumeSession is not null)
                info($"[{cmd.Id}] resuming this command's own recorded session (self-resume)");
        }

        var conventions = ConventionLoader.Load(projectRoot);

        var paused = false;
        var planGatePassed = false;
        var stopRefused = false;
        var succeeded = false;
        var workStaged = false;
        string? feedbackPhase = null;
        string? feedbackOutput = null;

        // Writers MUST be disposed before the final git add: FileStream buffers internally,
        // so an open log file can still look empty (or stale) to git (v0.1 research, unchanged).
        Directory.CreateDirectory(evidenceDirectory);
        // No test gate (no `test:` key) means no test.log at all, like a plan-only run.
        var hasTestGate = config.TestCommands.Count > 0;
        using (var claudeLog = new AttemptLogWriter(Path.Combine(evidenceDirectory, "claude.log")))
        using (var buildLog = new AttemptLogWriter(Path.Combine(evidenceDirectory, "build.log")))
        using (var testLog = hasTestGate ? new AttemptLogWriter(Path.Combine(evidenceDirectory, "test.log")) : null)
        {
            // === PLAN PHASE (spec FR-008-FR-011a): always runs first, once per run, still on the
            // invoking branch since it only reads/writes bookkeeping, never product code. ===
            while (attemptsUsed < maxAttempts && !planGatePassed && !paused)
            {
                var now = DateTimeOffset.Now;
                claudeLog.WritePhaseHeader("plan", now);

                // A retry that cannot resume a session starts a fresh one, which has never seen
                // the command: it gets the full plan prompt again, with the feedback appended.
                var planChecks = ChecksSection(await TouchedAsync());
                var planPrompt = feedbackPhase is null
                    ? PromptBuilder.BuildPlan(cmd, projectRoot, conventions, hasTestGate, planChecks)
                    : resumeSession is null
                        ? PromptBuilder.BuildPlan(cmd, projectRoot, conventions, hasTestGate, planChecks) + Environment.NewLine + PromptBuilder.BuildFailureFeedback(feedbackPhase, feedbackOutput!)
                        : PromptBuilder.BuildFailureFeedback(feedbackPhase, feedbackOutput!);

                info($"[{cmd.Id}] planning{(resumeSession is not null ? " (resumed session)" : "")}");
                var planResult = await agent.RunAsync(planPrompt, resumeSession, projectRoot, claudeLog.WriteLine);
                resumeSession = planResult.SessionId ?? resumeSession;

                if (!planResult.Succeeded)
                {
                    attemptsUsed++;
                    feedbackPhase = "plan";
                    feedbackOutput = planResult.TimedOut
                        ? $"the agent run timed out after {config.AgentTimeout.TotalMinutes:0} minutes"
                        : $"the agent process exited with code {planResult.ExitCode}";
                    info($"[{cmd.Id}] agent {(planResult.TimedOut ? "timed out" : "crashed")} during planning — counts as a failed attempt");
                    continue;
                }

                var openQuestions = PlnFile.ReadOpenQuestions(cmd.PlnPath);
                if (openQuestions.Count > 0)
                {
                    QaFile.AppendQuestions(cmd.QaPath, openQuestions);
                    paused = true;
                    info($"[{cmd.Id}] paused: {openQuestions.Count} question(s) need a human answer — see {Path.GetFileName(cmd.QaPath)}");
                    break;
                }

                planGatePassed = true; // nothing genuinely open — continue straight into execution (FR-010)
            }

            if (planGatePassed)
            {
                // Stop immediately before implementation, not at the start of the run: the plan
                // phase touches no code, so the app keeps running while planning (and through a
                // questions pause, since that path never reaches here at all). A stop failure
                // refuses to start work, same posture as the dirty-tree guard — the locked ports
                // the stop was meant to release are still locked (ontwerp-v0.1.md "Worker
                // integration"); status revert + commit happens after the log writers are disposed,
                // below, so this leaves a clean tree rather than a dirty one for the next run.
                if (config.HasRunServices)
                {
                    info($"[{cmd.Id}] stopping running services ({config.RunCommand} stop)");
                    var stopResult = await RunMfRunAsync("stop");
                    if (!stopResult.Succeeded)
                    {
                        info($"[{cmd.Id}] {config.RunCommand} stop failed (exit {stopResult.ExitCode}); refusing to start implementation (command stays ready)");
                        stopRefused = true;
                    }
                }

                if (!stopRefused)
                {
                    if (cmd.Branch is null)
                    {
                        // Branchless mode: no work branch in the frontmatter, so the agent's work
                        // lands directly on the invoking branch, folded into the claim commit.
                        info($"[{cmd.Id}] no work branch configured — working directly on '{invokingBranch}'");
                    }
                    else if (baseBranch is null)
                    {
                        info($"[{cmd.Id}] reusing existing branch {cmd.Branch}");
                        await git.CheckoutAsync(cmd.Branch);
                    }
                    else
                    {
                        info($"[{cmd.Id}] creating branch {cmd.Branch} from {baseBranch}");
                        await git.CreateBranchAsync(cmd.Branch, baseBranch);
                    }

                    // === EXECUTION PHASE: implement, then build/test with bounded retries (v0.1 mechanics) ===
                    feedbackPhase = null;
                    feedbackOutput = null;

                    // A section's commands: run sequentially; the first failure stops the sequence and
                    // its own output is the feedback (contracts/file-formats.md `.magnaflow/config.yml`).
                    // A path-scoped command whose paths the run did not touch is skipped, said in
                    // the console and the section's log, and counts as passed (worker-run.md step 5).
                    async Task<ProcessResult> RunSequentiallyAsync(
                        string section, IReadOnlyList<CheckCommand> commands, TouchedPaths? touched, Action<string> onOutputLine)
                    {
                        var result = new ProcessResult(0, "", "", false);
                        for (var i = 0; i < commands.Count; i++)
                        {
                            var command = commands[i];
                            if (touched is not null && !touched.Runs(command))
                            {
                                var why = $"no change under {command.PathList}";
                                info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: {section} {i + 1}/{commands.Count} skipped ({why})");
                                onOutputLine($"skipped {section} {i + 1}/{commands.Count}: {command.Run} ({why})");
                                continue;
                            }
                            result = await processes.RunShellAsync(command.Run, projectRoot, onOutputLine, config.CommandTimeout);
                            if (!result.Succeeded)
                                break;
                        }
                        return result;
                    }
                    while (attemptsUsed < maxAttempts && !succeeded)
                    {
                        attemptsUsed++;
                        var now = DateTimeOffset.Now;
                        claudeLog.WriteAttemptHeader(attemptsUsed, maxAttempts, now);
                        buildLog.WriteAttemptHeader(attemptsUsed, maxAttempts, now);
                        testLog?.WriteAttemptHeader(attemptsUsed, maxAttempts, now);

                        // The agent sees, per check, whether it would run for the changes so far.
                        var checks = ChecksSection(await TouchedAsync());
                        var feedback = feedbackPhase is null ? null : PromptBuilder.BuildFailureFeedback(feedbackPhase, feedbackOutput!, checks);
                        var prompt = feedback is null
                            ? PromptBuilder.BuildInitial(cmd, projectRoot, conventions, rerun, hasTestGate, checks)
                            : resumeSession is null
                                ? PromptBuilder.BuildInitial(cmd, projectRoot, conventions, rerun, hasTestGate, checks) + Environment.NewLine + feedback
                                : feedback;

                        state.Write("agent", attemptsUsed);
                        info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: agent working{(resumeSession is not null ? " (resumed session)" : "")}");
                        var agentResult = await agent.RunAsync(prompt, resumeSession, projectRoot, claudeLog.WriteLine);
                        resumeSession = agentResult.SessionId ?? resumeSession;

                        if (!agentResult.Succeeded)
                        {
                            feedbackPhase = "agent";
                            feedbackOutput = agentResult.TimedOut
                                ? $"the agent run timed out after {config.AgentTimeout.TotalMinutes:0} minutes"
                                : $"the agent process exited with code {agentResult.ExitCode}";
                            info($"[{cmd.Id}] agent {(agentResult.TimedOut ? "timed out" : "crashed")} — counts as a failed attempt");
                            continue;
                        }

                        // Touched files: once per attempt, right after the agent, before any check.
                        var touched = await TouchedAsync();
                        if (touched is not null)
                        {
                            foreach (var log in new[] { buildLog, testLog })
                            {
                                log?.WriteLine(touched.Summary());
                                if (touched.ForcesAll)
                                    log?.WriteLine($"{TouchedPaths.ConfigFile} changed: every command runs");
                            }
                            info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: {touched.Summary()}{(touched.ForcesAll ? $" — {TouchedPaths.ConfigFile} changed, every command runs" : "")}");
                        }

                        state.Write("build", attemptsUsed);
                        info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: build");
                        var build = await RunSequentiallyAsync("build", config.BuildCommands, touched, buildLog.WriteLine);
                        if (!build.Succeeded)
                        {
                            feedbackPhase = "build";
                            feedbackOutput = build.TimedOut ? "build timed out" : build.StdOut + "\n" + build.StdErr;
                            info($"[{cmd.Id}] build failed");
                            continue;
                        }

                        if (testLog is null)
                        {
                            info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: no test gate (test: not configured)");
                            succeeded = true;
                            continue;
                        }

                        if (touched is not null && config.TestCommands.All(c => !touched.Runs(c)))
                        {
                            // Every test command is scoped elsewhere: passes like the no-gate case,
                            // with its own line (decision 4 of prompts/0037).
                            info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: tests: all skipped, no touched paths");
                            await RunSequentiallyAsync("test", config.TestCommands, touched, testLog.WriteLine);
                            testLog.WriteLine("tests: all skipped, no touched paths");
                            succeeded = true;
                            continue;
                        }

                        state.Write("tests", attemptsUsed);
                        info($"[{cmd.Id}] attempt {attemptsUsed}/{maxAttempts}: tests");
                        var test = await RunSequentiallyAsync("test", config.TestCommands, touched, testLog.WriteLine);
                        if (!test.Succeeded)
                        {
                            feedbackPhase = "tests";
                            feedbackOutput = test.TimedOut ? "tests timed out" : test.StdOut + "\n" + test.StdErr;
                            info($"[{cmd.Id}] tests failed");
                            continue;
                        }

                        succeeded = true;
                    }

                    // --- Work plane: commit the agent's code changes (never .magnaflow/ or docs/prompts/) ---
                    // Branchless, the work stays staged and rides along to the terminal commit below;
                    // nothing may be committed or pushed between the claim commit and its amend.
                    state.Write("finishing", attemptsUsed);
                    await git.StageAllExceptBookkeepingAsync();
                    workStaged = cmd.Branch is null;
                    if (cmd.Branch is not null)
                    {
                        if (await git.HasStagedChangesAsync())
                            await git.CommitAsync(workCommitMessage);
                        await PushToRemoteAsync(ctx, cmd.Branch);
                        await git.CheckoutAsync(invokingBranch);
                    }
                }
            }
        } // logs flushed & closed here, before any staging (v0.1 bug-fix invariant)

        if (stopRefused)
        {
            cmd.WriteAttempts(attemptsUsed);
            cmd.WriteStatus(CmdStatus.Ready);
            await git.StagePathAsync(cmdPathRelative);
            if (File.Exists(cmd.PlnPath))
                await git.StagePathAsync(RelPath(cmd.PlnPath));
            await git.StageIfPresentAsync(evidenceDirRelative);
            await git.CommitAsync($"mf-worker: {cmd.Id} -> ready ({config.RunCommand} stop failed)");
            await PushToRemoteAsync(ctx, invokingBranch);
            state.Delete();
            return ExitCodes.PreconditionRefused;
        }

        if (paused)
        {
            SessionEvidence.Write(evidenceDirectory, resumeSession);
            cmd.WriteAttempts(attemptsUsed); // unchanged unless a plan-phase crash consumed one (FR-011a)
            cmd.WriteStatus(CmdStatus.Questions);
            await git.StagePathAsync(cmdPathRelative);
            if (File.Exists(cmd.PlnPath))
                await git.StagePathAsync(RelPath(cmd.PlnPath));
            await git.StagePathAsync(RelPath(cmd.QaPath));
            await git.StageIfPresentAsync(evidenceDirRelative);
            await git.CommitAsync($"mf-worker: {cmd.Id} -> questions");
            await PushToRemoteAsync(ctx, invokingBranch);
            await RunAfterRunHookAsync(ctx, "questions");
            state.Delete();

            session.SessionId = resumeSession;
            session.Group = cmd.Group;
            return ExitCodes.Success; // a legitimate pause is not a failure (research R8)
        }

        // --- Terminal outcome: done (planned + succeeded) or aborted (any other non-success reason) ---
        var isDone = planGatePassed && succeeded;
        var abortReason = isDone ? null : AbortReason(planGatePassed, attemptsUsed, maxAttempts, feedbackPhase);

        state.Write("finishing", attemptsUsed); // also a run that never reached the work plane
        if (!await EndTerminalAsync(ctx, isDone, attemptsUsed, resumeSession,
                fallbackRst: () => RstFile.WriteFallback(cmd.RstPath, isDone, attemptsUsed, abortReason, cmd.Title, rerun),
                outcomeCommitMessage: $"mf-worker: {cmd.Id} -> {(isDone ? "done" : "aborted")} ({attemptsUsed} attempt(s))",
                outcomeLine: $"{(isDone ? "done" : "ABORTED")} after {attemptsUsed} attempt(s); work {(cmd.Branch is null ? $"on '{invokingBranch}'" : $"branch: {cmd.Branch}")}",
                foldInto: workStaged ? claimCommit : null, workStaged, workCommitMessage))
            return ExitCodes.EnvironmentError; // state.yml stays: the command is still `running` in git

        session.SessionId = resumeSession;
        session.Group = cmd.Group;

        // Promote the stable instance (docs/decisions/0018-stable-instance.md) only now, after the
        // terminal commit: it publishes a committed tree no agent is editing. Only a branchless done
        // puts new work on this branch. The rst is already committed, so the outcome is one line for
        // mf-watch's log and mf-run's own state.yml — never a status, rst or exit-code change.
        if (isDone && cmd.Branch is null && config.HasRunStable)
        {
            var promoteResult = await RunMfRunAsync("promote");
            info($"[{cmd.Id}] {config.RunCommand} promote: exit {promoteResult.ExitCode}");
        }

        state.Delete();

        return isDone ? ExitCodes.Success : ExitCodes.TaskFailed;
    }

    private string RelPath(string absolute) => Path.GetRelativePath(projectRoot, absolute).Replace('\\', '/');

    /// <summary>What the steps a run shares with `recover` need to know about the command.</summary>
    private sealed record RunContext(
        CmdFile Cmd, string InvokingBranch, string? Remote, string? AfterRunHook,
        string EvidenceDirectory, string EvidenceDirRelative);

    /// <summary>hooks.after_run resolves like an action's script (extensionless per OS). A script
    /// that is not there is a config error before anything is written, so a typo costs no work.</summary>
    private bool TryResolveAfterRunHook(string id, out string? hook)
    {
        hook = null;
        if (config.AfterRunHook is null)
            return true;
        var resolved = ScriptResolver.Resolve(Path.GetFullPath(Path.Combine(projectRoot, config.AfterRunHook)), _isWindows);
        if (resolved.Path is null)
        {
            info($"[{id}] hooks.after_run script not found: tried {string.Join(", ", resolved.Attempted)}");
            return false;
        }
        hook = resolved.Path;
        return true;
    }

    // All state lives in git, so when a remote is configured both planes are pushed: the work
    // branch after the work commit, the invoking branch after each bookkeeping commit. A failed
    // push (offline, protected branch) is a warning, never a failed command — everything is
    // already committed locally.
    private async Task PushToRemoteAsync(RunContext c, string branch)
    {
        if (c.Remote is null) return;
        try
        {
            info($"[{c.Cmd.Id}] pushing {branch} to {c.Remote}");
            await git.PushAsync(c.Remote, branch);
        }
        catch (GitException ex)
        {
            info($"[{c.Cmd.Id}] push of {branch} to {c.Remote} failed ({ex.Message}) — commits remain local");
        }
    }

    // mf-run stop/start (docs/decisions/0010-mf-run-design.md "Worker integration"): process spawn
    // and exit code only, no library reference either way. A spawn failure (mf-run not
    // installed/found) is treated the same as mf-run itself exiting non-zero.
    private async Task<ProcessResult> RunMfRunAsync(string verb)
    {
        try
        {
            return await processes.RunExecutableAsync(config.RunCommand, [verb, "--project", projectRoot], projectRoot);
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, "", ex.Message, TimedOut: false);
        }
    }

    // hooks.after_run (worker-run.md "After-run hook"): the project's own script, after the
    // outcome commit and its push, so it sees a committed tree and may commit itself. It never
    // changes the outcome: a failure, a timeout or a tree it left dirty is a warning in the rst
    // (already committed, hence a follow-up commit of just that file) and one console line.
    private async Task RunAfterRunHookAsync(RunContext c, string status)
    {
        var (cmd, invokingBranch, afterRunHook, evidenceDirectory, evidenceDirRelative) =
            (c.Cmd, c.InvokingBranch, c.AfterRunHook, c.EvidenceDirectory, c.EvidenceDirRelative);
        if (afterRunHook is null) return;
        info($"[{cmd.Id}] running hooks.after_run ({config.AfterRunHook} {cmd.Id} {status})");
        try
        {
            var headBefore = await git.GetHeadCommitAsync();
            string? problem = null;
            Directory.CreateDirectory(evidenceDirectory);
            using (var hookLog = new AttemptLogWriter(Path.Combine(evidenceDirectory, "hook.log")))
            {
                hookLog.WritePhaseHeader($"after_run {status}", DateTimeOffset.Now);
                try
                {
                    var result = await processes.RunExecutableAsync(
                        afterRunHook, [cmd.Id, status], projectRoot, hookLog.WriteLine, config.HookTimeout);
                    if (result.TimedOut)
                        problem = $"timed out after {config.HookTimeout.TotalMinutes:0} minute(s)";
                    else if (result.ExitCode != 0)
                        problem = $"exited with code {result.ExitCode}";
                }
                catch (Exception ex)
                {
                    problem = $"could not be started: {ex.Message}";
                }
                if (problem is not null)
                    hookLog.WriteLine($"after_run {problem}");
            } // closed before any staging, like the other logs

            // The hook's own log is not "dirty": a project that tracks .magnaflow/ gets it
            // committed below; everywhere else it is ignored and never shows up here.
            await git.StageIfPresentAsync(evidenceDirRelative);
            bool IsEvidence(string path) =>
                path.TrimEnd('/') == evidenceDirRelative
                || path.StartsWith(evidenceDirRelative + "/", StringComparison.Ordinal)
                || (path.EndsWith('/') && evidenceDirRelative.StartsWith(path, StringComparison.Ordinal));
            var dirty = await git.GetDirtyPathsAsync();
            var leftDirty = dirty.Where(p => !IsEvidence(p)).ToList();

            var problems = new List<string>();
            if (problem is not null)
                problems.Add(problem);
            if (leftDirty.Count > 0)
                problems.Add($"left the working tree dirty ({string.Join(", ", leftDirty.Take(5))}{(leftDirty.Count > 5 ? ", …" : "")}); the next run refuses until it is clean");

            var toCommit = new List<string>();
            if (problems.Count > 0)
            {
                var warning = $"hooks.after_run ({config.AfterRunHook}) {string.Join(" and ", problems)}. Its output is in {evidenceDirRelative}/hook.log on the machine that ran it.";
                info($"[{cmd.Id}] warning: {warning}");
                // A pause has no rst, and writing one would change the lifecycle: the console
                // line and hook.log are the whole warning then.
                if (RstFile.Exists(cmd.RstPath))
                {
                    RstFile.AppendWarning(cmd.RstPath, warning);
                    toCommit.Add(RelPath(cmd.RstPath));
                }
            }
            if (dirty.Any(IsEvidence))
                toCommit.Add(evidenceDirRelative);
            if (toCommit.Count > 0)
                await git.CommitPathsAsync($"mf-worker: {cmd.Id} -> after_run hook {(problems.Count > 0 ? "warning" : "log")}", toCommit);

            // Whatever the hook committed, and the warning, go out like every outcome commit.
            if (await git.GetHeadCommitAsync() != headBefore)
                await PushToRemoteAsync(c, invokingBranch);
        }
        catch (Exception ex) when (ex is GitException or IOException or UnauthorizedAccessException)
        {
            // The outcome is committed; nothing about the hook may change it or the exit code.
            error($"[{cmd.Id}] hooks.after_run: could not record the hook's result: {ex.Message}");
        }
    }

    /// <summary>
    /// The terminal step of a run (worker-run.md "The run", steps 7 and 8), also the way
    /// `recover` ends a command whose attempts are used up: attempts and status, the fallback rst
    /// when there is none, `mf-run start`, the terminal commit, the push and the after-run hook.
    /// Returns false when the terminal commit was lost (said on stderr; the caller exits 4).
    /// </summary>
    private async Task<bool> EndTerminalAsync(
        RunContext c, bool isDone, int attemptsUsed, string? sessionId, Action fallbackRst,
        string outcomeCommitMessage, string outcomeLine, string? foldInto, bool workStaged, string workCommitMessage)
    {
        var cmd = c.Cmd;
        var cmdPathRelative = RelPath(cmd.FilePath);

        SessionEvidence.Write(c.EvidenceDirectory, sessionId);
        cmd.WriteAttempts(attemptsUsed);
        cmd.WriteStatus(isDone ? CmdStatus.Done : CmdStatus.Aborted);
        if (!RstFile.Exists(cmd.RstPath)) // FR-017's "MUST ensure" — a safety net, not the agent's normal path
            fallbackRst();

        // Start after any terminal status, done and aborted both — the last successful build may
        // still be perfectly runnable, and looking at it is often how a human diagnoses an aborted
        // run (ontwerp-v0.1.md "Worker integration"). A start failure is a warning, never a retry
        // and never a status change: append to the rst (before it's staged below) and move on.
        if (config.HasRunServices)
        {
            info($"[{cmd.Id}] starting services ({config.RunCommand} start)");
            var startResult = await RunMfRunAsync("start");
            if (!startResult.Succeeded)
            {
                RstFile.AppendWarning(cmd.RstPath, $"{config.RunCommand} start failed (exit {startResult.ExitCode}):\n{startResult.StdOut}{startResult.StdErr}");
                info($"[{cmd.Id}] {config.RunCommand} start failed (exit {startResult.ExitCode}); see {Path.GetFileName(cmd.RstPath)} for details");
            }
        }

        // Fold the whole branchless run into the claim commit — only when there was a work plane
        // at all (a run that never got past planning is already one commit, and its message should
        // say so), and only where amending is provably safe, checked here and nowhere earlier: HEAD must still be exactly the commit this run
        // wrote (the agent may have committed on its own, and a resumed run starts from a tree the
        // worker did not just commit), and that commit must not have reached a remote, or the
        // amend would turn into a force-push. Either condition failing is not an error: the run
        // simply lands as two commits, the way it always did.
        var fold = workStaged
                   && foldInto is not null
                   && await git.GetHeadCommitAsync() == foldInto
                   && !await git.IsOnRemoteTrackingRefAsync(foldInto);
        if (!fold && workStaged && await git.HasStagedChangesAsync())
            await git.CommitAsync(workCommitMessage);

        // The one durable output of the whole run. Losing it is the worst outcome the worker has —
        // the work is on disk, the status says done, and nothing is recorded — so it does not get
        // to end as one grey line at the bottom of a 25-minute scroll.
        try
        {
            await git.StagePathAsync(cmdPathRelative);
            if (File.Exists(cmd.PlnPath))
                await git.StagePathAsync(RelPath(cmd.PlnPath));
            await git.StagePathAsync(RelPath(cmd.RstPath));
            await git.StageIfPresentAsync(c.EvidenceDirRelative);
            if (fold)
                await git.AmendCommitAsync(workCommitMessage);
            else
                await git.CommitAsync(outcomeCommitMessage);
        }
        catch (GitException ex)
        {
            error($"[{cmd.Id}] the run finished ({(isDone ? "done" : "aborted")} after {attemptsUsed} attempt(s)) but its commit FAILED: {ex.Message}");
            error($"[{cmd.Id}] {Path.GetFileName(cmd.FilePath)} and {Path.GetFileName(cmd.RstPath)} are written but uncommitted, and the work is still in the tree.");
            error($"[{cmd.Id}] nothing was pushed. The next run will refuse on a dirty working tree until someone commits this by hand.");
            return false;
        }
        await PushToRemoteAsync(c, c.InvokingBranch);

        info($"[{cmd.Id}] {outcomeLine}");

        await RunAfterRunHookAsync(c, isDone ? "done" : "aborted");
        return true;
    }

    /// <summary>
    /// Undoes a failed claim: unstage first, then put the kept bytes back (cmd file, and an rst a
    /// re-run deleted). Each step is tried even if the other fails; if either fails, one stderr
    /// line names the files left changed. Never throws — the caller rethrows git's own error.
    /// </summary>
    private async Task RollBackClaimAsync(
        CmdFile cmd, string cmdPathRelative, byte[] cmdBytes, string? rstPathRelative, byte[]? rstBytes)
    {
        var cleanedUp = true;
        try
        {
            await git.UnstagePathsAsync(rstPathRelative is null ? [cmdPathRelative] : [cmdPathRelative, rstPathRelative]);
        }
        catch (Exception)
        {
            cleanedUp = false;
        }
        try
        {
            File.WriteAllBytes(cmd.FilePath, cmdBytes);
            if (rstBytes is not null)
                File.WriteAllBytes(cmd.RstPath, rstBytes);
        }
        catch (Exception)
        {
            cleanedUp = false;
        }
        if (!cleanedUp)
            error($"[{cmd.Id}] claim failed and could not be fully undone; files left changed: {cmdPathRelative}"
                  + (rstPathRelative is null ? "" : $", {rstPathRelative}"));
    }

    /// <summary>
    /// Why an unsuccessful run aborted. Never names an empty phase: when no phase ran at all (no
    /// attempt was left to spend), it says so instead.
    /// </summary>
    public static string AbortReason(bool planGatePassed, int attemptsUsed, int maxAttempts, string? lastFailingPhase)
    {
        if (lastFailingPhase is null)
            return $"no phase ran: {attemptsUsed} of {maxAttempts} attempt(s) were already used before this run could start one";
        return planGatePassed
            ? $"{lastFailingPhase} kept failing after {attemptsUsed} attempt(s)"
            : $"planning failed after {attemptsUsed} attempt(s); last failing phase: {lastFailingPhase}";
    }
}

using MagnaFlow.WorkerController.Infrastructure;
using MagnaFlow.WorkerController.Prompts;

namespace MagnaFlow.WorkerController.Execution;

public sealed partial class TaskRunner
{
    public const string RefusedPrefix = "refused: ";

    /// <summary>
    /// `mf-worker recover` (docs/specs/worker/recover.md): sets an interrupted run back. The one
    /// place that decides whether that is safe: the command is `running`, a worker on this
    /// machine claimed it (state.yml), that worker is gone, and the tree is clean. It costs one
    /// attempt: back to `ready` while attempts remain, else `aborted` through the run's own
    /// terminal step. A refusal is exit 3 and one stdout line `refused: &lt;reason&gt;`, and
    /// writes nothing. It never looks at why the worker died and never continues its work.
    /// </summary>
    public async Task<int> RecoverAsync(string cmdId)
    {
        int Refuse(string reason)
        {
            info(RefusedPrefix + reason);
            return ExitCodes.PreconditionRefused;
        }

        if (!await git.IsAvailableAsync())
        {
            error("git is not available on this machine");
            return ExitCodes.EnvironmentError;
        }

        // The work-branch guard, as for `run`: the lane on a work branch is a frozen snapshot.
        var commands = PromptScanner.Scan(projectRoot);
        var invokingBranch = await git.GetCurrentBranchAsync();
        if (commands.FirstOrDefault(c => c.Cmd?.Branch is not null && c.Cmd.Branch == invokingBranch) is { } owner)
            return Refuse($"the working copy is on '{invokingBranch}', the work branch of {owner.Id}");

        var scanned = PromptScanner.FindById(commands, cmdId);
        if (scanned is null)
        {
            error($"unknown command '{cmdId}' (no matching NNNN-cmd-name.md under docs/prompts/)");
            return ExitCodes.UsageError;
        }
        if (scanned.IsMalformed)
        {
            error($"[{scanned.Id}] malformed: {scanned.Error}");
            return ExitCodes.UsageError;
        }
        var cmd = scanned.Cmd!;
        if (!TryResolveAfterRunHook(cmd.Id, out var afterRunHook))
            return ExitCodes.UsageError;

        // --- The four checks, in order; nothing is written until all pass ---
        if (cmd.Status != CmdStatus.Running)
            return Refuse($"{cmd.Id} is {cmd.Status.ToYaml()}, not running");

        var evidenceDirectory = CmdFile.EvidenceDirectory(projectRoot, cmd.Id);
        var (claimedHere, worker) = RunState.Read(evidenceDirectory);
        if (!claimedHere)
            return Refuse($"{cmd.Id} was not claimed by a worker on this machine");
        if (worker is null)
            return Refuse($"{cmd.Id} has an unreadable {RunState.FileName}"); // names no process: nothing is proven
        if (RunState.IsLive(worker, _probe))
            return Refuse($"{cmd.Id} is still running (pid {worker.Pid})");

        var dirty = await git.GetDirtyPathsAsync();
        if (dirty.Count > 0)
            return Refuse($"the working tree has changes ({dirty.Count} path{(dirty.Count == 1 ? "" : "s")})");

        // --- An interruption costs an attempt, so a command that keeps getting killed stops ---
        var maxAttempts = Math.Max(1, cmd.MaxAttempts ?? config.MaxAttempts);
        var attemptsUsed = cmd.Attempts + 1;
        var cmdPathRelative = RelPath(cmd.FilePath);
        var ctx = new RunContext(cmd, invokingBranch, await git.GetRemoteAsync(), afterRunHook,
            evidenceDirectory, RelPath(evidenceDirectory));
        void Warn(string message) => error($"[{cmd.Id}] {message}");

        if (attemptsUsed < maxAttempts)
        {
            var bytesBefore = File.ReadAllBytes(cmd.FilePath);
            try
            {
                cmd.WriteAttempts(attemptsUsed);
                cmd.WriteStatus(CmdStatus.Ready);
                await git.CommitPathsAsync(
                    $"mf-worker: {cmd.Id} -> ready (interrupted, attempt {attemptsUsed}/{maxAttempts} used)", [cmdPathRelative]);
            }
            catch (GitException)
            {
                // Not committed: the command stays `running` and state.yml stays, as before the call.
                try { File.WriteAllBytes(cmd.FilePath, bytesBefore); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warn($"recover failed and {cmdPathRelative} is left changed");
                }
                throw; // the command prints git's message and exits 4
            }
            RunState.Delete(evidenceDirectory, Warn);
            await PushToRemoteAsync(ctx, invokingBranch);
            info($"[{cmd.Id}] interrupted run set back to ready (attempt {attemptsUsed}/{maxAttempts} used)");
            return ExitCodes.Success;
        }

        if (!await EndTerminalAsync(ctx, isDone: false, attemptsUsed, sessionId: null,
                fallbackRst: () => RstFile.WriteInterruptedFallback(cmd.RstPath, attemptsUsed, maxAttempts, cmd.Title),
                outcomeCommitMessage: $"mf-worker: {cmd.Id} -> aborted (interrupted, {attemptsUsed} attempt(s))",
                outcomeLine: $"interrupted {attemptsUsed} times: aborted",
                foldInto: null, workStaged: false, workCommitMessage: ""))
            return ExitCodes.EnvironmentError;
        RunState.Delete(evidenceDirectory, Warn);
        return ExitCodes.TaskFailed;
    }
}

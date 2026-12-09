using MagnaFlow.MfWatch.Actions;
using MagnaFlow.MfWatch.Config;
using MagnaFlow.MfWatch.Infrastructure;
using MagnaFlow.MfWatch.Notify;
using MagnaFlow.MfWatch.Polling;
using MagnaFlow.MfWatch.Prompts;

namespace MagnaFlow.MfWatch.Watch;

/// <summary>
/// One poll cycle (ontwerp-v0.1.md "What it does — and all it does"): pull, scan, run ready
/// commands one at a time (with git_sync each followed by push, pull and a rescan), push, notify. mf-watch reads statuses and exit codes only — the
/// worker's own status transitions (running -> questions/done/aborted) are the sole source of
/// truth for what happened; mf-watch never guesses beyond re-reading the file it already knows
/// the id of.
/// </summary>
public sealed class WatchLoop(
    WatchConfig config,
    IGitClient git,
    IProcessRunner processes,
    string projectRoot,
    Action<string> log,
    INotifier notifier,
    IClock? clock = null,
    TimeZoneInfo? timeZone = null,
    TimeSpan? besideSlice = null)
{
    private const string RefusedPrefix = "refused: ";
    private const string SkippedPrefix = "skipped: ";

    private readonly IClock _clock = clock ?? new SystemClock();
    private readonly TimeZoneInfo _zone = timeZone ?? TimeZoneInfo.Local;

    // The baseline for an `at` action that has never run (docs/specs/concepts/actions.md): a new
    // machine must not fire a nightly job at noon.
    private readonly DateTimeOffset _startedAt = (clock ?? new SystemClock()).UtcNow;

    // Per-process memory for actions, like the pull notice: the refusal last logged per action (a
    // run past the guards clears it), request files whose delete failed (held open on Windows; the
    // next poll retries the delete, never the run), and the mtime of an actions.yml whose errors
    // (the file's, or each invalid action's) were already logged.
    private readonly Dictionary<string, string> _loggedRefusals = [];
    private readonly HashSet<string> _undeletedRequests = [];
    private DateTime? _invalidActionsFileMtime;

    // A `tree: none` action may run beside a worker run (docs/specs/watch/mf-watch.md#beside-a-worker-run):
    // at most one at a time, held here until it is done. Its outcome is handled on its own
    // continuation, so the memory it shares with the poll is read and written under _gate.
    private readonly TimeSpan _besideSlice = besideSlice ?? TimeSpan.FromSeconds(1);
    private readonly object _gate = new();
    private Task? _besideAction;
    private string? _besideActionName;
    private bool _dispatching;

    private bool BesideActionRunning => _besideAction is { IsCompleted: false };

    /// <summary>The earliest time after the last poll at which a scheduled action falls due, left
    /// out: actions refused in that poll. Null without actions.yml or a scheduled action.</summary>
    public DateTimeOffset? NextActionDue { get; private set; }

    // In-memory only: the `running` commands this process already asked the worker to recover
    // (docs/specs/watch/mf-watch.md#one-poll step 3). Once per interruption: an id leaves the set
    // when mf-watch dispatches it again, so a refusal is said once and not on every poll.
    private readonly HashSet<string> _recoverTried = [];

    // The last pull failure that was notified (docs/prompts/0025): a diverged or unreachable remote
    // is said once, not every poll. Cleared by the next successful pull.
    private string? _pullFailureKey;

    /// <summary>True while a worker spawn is awaited or an action still runs beside the poll — the
    /// Ctrl+C handler uses it to say a second Ctrl+C aborts the worker.</summary>
    public bool IsDispatching => _dispatching || BesideActionRunning;

    /// <summary>The daemon: poll, sleep, repeat — or a single poll with <paramref name="once"/>.
    /// Cancellation stops the loop, never the worker: a poll in progress finishes its current
    /// dispatch (and its push), then the loop exits; a sleep is cut short at once. An action still
    /// running beside the poll is waited for, like a worker run: killing it would leave its log
    /// block open and no last.yml.</summary>
    public async Task RunAsync(BackoffScheduler scheduler, bool once, CancellationToken cancellationToken)
    {
        try
        {
            await LoopAsync(scheduler, once, cancellationToken);
        }
        finally
        {
            if (_besideAction is { IsCompleted: false } beside)
            {
                log($"waiting for action {_besideActionName} to finish");
                await beside;
            }
        }
    }

    private async Task LoopAsync(BackoffScheduler scheduler, bool once, CancellationToken cancellationToken)
    {
        while (true)
        {
            var activity = await PollOnceAsync(cancellationToken);
            scheduler.RecordPoll(activity);

            if (once || cancellationToken.IsCancellationRequested)
                return;

            var sleep = SleepFor(scheduler.Current);
            log($"sleeping {sleep}");
            try
            {
                // Sliced, not one long delay, so a wake file can cut the sleep short (Polling/WakeFile.cs).
                if (await WakeFile.SleepAsync(sleep, projectRoot, cancellationToken))
                    log("wake requested (.magnaflow/mf-watch.wake) — polling now");
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>The backoff interval, cut short to the next due action. The interval itself does
    /// not change: a scheduled action is not activity.</summary>
    public TimeSpan SleepFor(TimeSpan interval)
    {
        if (NextActionDue is not { } due)
            return interval;
        var until = TimeSpan.FromSeconds(Math.Ceiling((due - _clock.UtcNow).TotalSeconds));
        if (until <= TimeSpan.Zero)
            until = TimeSpan.FromSeconds(1);
        return until < interval ? until : interval;
    }

    /// <summary>Runs one full poll cycle. Returns true if anything happened (activity), which the
    /// caller feeds into the adaptive backoff.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken cancellationToken = default)
    {
        var activity = false;
        var synced = true;

        if (config.GitSync)
        {
            var pulled = await PullAsync();
            synced = pulled is not null;
            activity |= pulled == true;
        }

        var commands = PromptStatusScanner.Scan(projectRoot, warning => log($"scan warning: {warning}"));

        // A `running` command at a scan is not a run of this process (it waits for its one worker):
        // it may be an interrupted run. The worker decides; one that it set back is `ready` in the
        // fresh scan and is dispatched below, in queue order. Never on an unsynced tree.
        if (synced && await RecoverInterruptedAsync(commands, cancellationToken))
        {
            activity = true;
            commands = PromptStatusScanner.Scan(projectRoot, warning => log($"scan warning: {warning}"));
        }

        // A tree that could not be synced may be behind the remote: never dispatch on it
        // (docs/prompts/0025). The next poll whose pull succeeds picks the ready commands up.
        if (!synced)
            log("dispatch skipped: the working copy could not be synced");

        // Strictly one command at a time, each taken from a fresh scan. With git_sync every finished
        // command is pushed and pulled at once (docs/specs/watch/mf-watch.md#one-poll step 4), so it
        // reaches the remote right away and the next one is run as the remote has it now. Each id
        // runs at most once per poll: a worker that leaves its command `ready` cannot spin.
        var dispatched = new HashSet<string>();
        while (synced)
        {
            // Shutdown means no new dispatch; the poll still ends normally so the push below
            // carries whatever the worker that just finished committed.
            if (cancellationToken.IsCancellationRequested)
                break;
            var cmd = commands.FirstOrDefault(c => c.IsReady && !dispatched.Contains(c.Id));
            if (cmd is null)
                break;

            dispatched.Add(cmd.Id);
            await RunOneAsync(cmd, cancellationToken);
            activity = true;

            if (config.GitSync)
            {
                // A failed pull (also the one inside a rejected push) leaves the tree unsynced:
                // no further dispatch, no scheduled actions, no final push.
                if (!await PushAsync() || await PullAsync() is null)
                {
                    synced = false;
                    log("dispatch stopped: the working copy could not be synced after a command");
                    break;
                }
            }

            commands = PromptStatusScanner.Scan(projectRoot, warning => log($"scan warning: {warning}"));
            if (await RecoverInterruptedAsync(commands, cancellationToken))
                commands = PromptStatusScanner.Scan(projectRoot, warning => log($"scan warning: {warning}"));
        }

        activity |= await RunActionsAsync(synced, cancellationToken);

        // No push after a failed pull either: a diverged push is only rejected, and its retry
        // would run into the same failure again. The next successful poll pushes.
        if (config.GitSync && synced)
            await PushAsync();

        return activity;
    }

    /// <summary>`git pull --rebase`. Returns whether HEAD moved, or null when the pull failed (the
    /// tree is not synced). A failure notifies once per distinct state (failure kind + local and
    /// upstream HEAD); the same state on later polls is one log line, no notification.</summary>
    private async Task<bool?> PullAsync()
    {
        try
        {
            var pulled = await git.PullAsync();
            log(pulled ? "git pull: new commits" : "git pull: up to date");
            _pullFailureKey = null;
            return pulled;
        }
        catch (GitException ex)
        {
            var conflict = ex as GitConflictException;

            // Branch follow comes before the notify-once return below: it is tried on every
            // failing poll, or a successor pushed an hour later would never be seen.
            string? gone = null;
            if (conflict is null && config.FollowBranch)
            {
                var follow = await TryFollowBranchAsync();
                if (follow.Switched)
                    return await PullAfterSwitchAsync();
                gone = follow.NotSwitched;
            }

            var kind = conflict is not null ? "conflict" : gone is not null ? $"gone {gone}" : "failed";
            var key = $"{kind} {await git.SyncStateAsync()}";
            if (key == _pullFailureKey)
            {
                log($"git pull still failing, state unchanged since the last notice: {gone ?? ex.Message}");
                return null;
            }

            if (conflict is not null && ConflictAction() is { } action)
                return await ResolveConflictAsync(conflict, action);

            _pullFailureKey = key;
            if (gone is not null)
            {
                log(gone);
                await notifier.NotifyAsync("mf-watch: branch gone", gone);
            }
            else
            {
                await ReportPullFailureAsync(ex);
            }
            return null;
        }
    }

    private async Task ReportPullFailureAsync(GitException ex)
    {
        if (ex is GitConflictException conflict)
        {
            log($"git pull --rebase: conflict in {string.Join(", ", conflict.Files)}; rebase aborted, tree unchanged");
            await notifier.NotifyAsync("mf-watch: git pull conflict",
                $"rebase conflict in {string.Join(", ", conflict.Files)}; aborted, nothing dispatched until it is resolved by hand");
        }
        else
        {
            log($"git pull failed: {ex.Message}");
            await notifier.NotifyAsync("mf-watch: git pull failed", ex.Message);
        }
    }

    /// <summary>Branch follow (docs/specs/watch/mf-watch.md#branch-follow), after a pull that failed
    /// without a conflict. Three answers: default (the branch is not gone, or that cannot be told:
    /// a plain pull failure), Switched (mf-watch is on the successor now), or NotSwitched (the
    /// branch is gone and mf-watch stayed; the value is the whole sentence with the reason).
    /// "Gone" is decided by `ls-remote` alone, never by the pull's error text.</summary>
    private async Task<(bool Switched, string? NotSwitched)> TryFollowBranchAsync()
    {
        string remote, old, reason;
        IReadOnlyList<string> later;
        try
        {
            if (await git.UpstreamAsync() is not { } upstream)
                return default;
            (remote, old) = upstream;
            var branches = await git.RemoteBranchesAsync(remote);
            if (branches.Contains(old))
                return default;

            later = BranchSuccessor.Later(old, branches);
            if (later.Count == 0)
                reason = "no successor";
            else if (later.Count > 1)
                reason = $"several candidates: {string.Join(", ", later)}";
            else if (!await git.IsCleanAsync())
                reason = "the working tree is dirty";
            else if (await git.UnpushedCountAsync(remote) is var unpushed and > 0)
                reason = $"{unpushed} local commit(s) are not on {remote}";
            else
                reason = "";
        }
        catch (GitException)
        {
            return default; // the remote or a guard could not be asked: nothing is proven
        }

        if (reason.Length == 0)
        {
            try
            {
                await git.SwitchToAsync(remote, later[0]);
                var switched = $"branch {old} is gone on {remote}; switched to {later[0]}";
                log(switched);
                await notifier.NotifyAsync("mf-watch: branch switched", switched);
                return (true, null);
            }
            catch (GitException ex)
            {
                reason = ex.Message; // "git fetch failed: …" or "git switch failed: …"
            }
        }
        return (false, $"branch {old} is gone on {remote}; not switched: {reason}");
    }

    /// <summary>The pull on the successor branch. The switch itself is the activity; a failure here
    /// is an ordinary pull failure on the new branch. Never recurses: it goes to git directly.</summary>
    private async Task<bool?> PullAfterSwitchAsync()
    {
        try
        {
            var pulled = await git.PullAsync();
            log(pulled ? "git pull: new commits" : "git pull: up to date");
            _pullFailureKey = null;
            return true;
        }
        catch (GitException ex)
        {
            _pullFailureKey = $"{(ex is GitConflictException ? "conflict" : "failed")} {await git.SyncStateAsync()}";
            await ReportPullFailureAsync(ex);
            return null;
        }
    }

    /// <summary>The `on_conflict` action when it is set and defined in a valid actions.yml, else
    /// null (then a conflict is handled exactly as without auto-resolve).</summary>
    private string? ConflictAction()
    {
        if (config.OnConflict is not { } name || !File.Exists(WatchActions.FilePath(projectRoot)))
            return null;
        var actions = WatchActions.Load(projectRoot).Actions;
        return actions?.Any(a => a.Name == name) == true ? name : null;
    }

    /// <summary>Auto-resolve (docs/specs/watch/mf-watch.md#git-sync): run the `on_conflict` action,
    /// then pull once more. Only that pull succeeding counts; its result is returned as the pull's.
    /// Otherwise the conflict is notified and the state after the attempt is remembered, so the
    /// same state on a later poll neither runs the action again nor notifies. Never recurses: the
    /// second pull goes to git directly.</summary>
    private async Task<bool?> ResolveConflictAsync(GitConflictException conflict, string action)
    {
        var files = string.Join(", ", conflict.Files);
        log($"git pull --rebase: conflict in {files}; rebase aborted, running action {action}");
        var headBefore = await git.HeadAsync();
        await RunActionAsync(action, "conflict");

        try
        {
            var pulled = await git.PullAsync();
            var headAfter = await git.HeadAsync();
            log($"conflict in {files} resolved by action {action}");
            await notifier.NotifyAsync("mf-watch: git conflict resolved",
                $"rebase conflict in {files} resolved by action {action}; review its commits");
            _pullFailureKey = null;
            return pulled || headBefore != headAfter;
        }
        catch (GitException ex)
        {
            // The state after the attempt: the action may have committed, and the next poll sees that.
            _pullFailureKey = $"{(ex is GitConflictException ? "conflict" : "failed")} {await git.SyncStateAsync()}";
            log($"git pull --rebase after action {action}: {ex.Message}; conflict not resolved");
            await notifier.NotifyAsync("mf-watch: git pull conflict",
                $"rebase conflict in {files}; action {action} did not resolve it; see .magnaflow/actions/{action}.log");
            return null;
        }
    }

    /// <summary>Pushes, with one rebase-pull and retry on a rejection. Returns false only when that
    /// rebase-pull failed, i.e. the tree is no longer synced; a failed push itself is notified.</summary>
    private async Task<bool> PushAsync()
    {
        try
        {
            if (await git.PushAsync() == PushOutcome.Pushed)
            {
                log("git push: ok");
                return true;
            }

            // Someone else pushed in the meantime: replay our commits on top and try once more.
            log("git push: rejected (remote has new commits); pulling with rebase and retrying once");
            if (await PullAsync() is null)
                return false;

            if (await git.PushAsync() == PushOutcome.Pushed)
            {
                log("git push: ok (after rebase)");
                return true;
            }

            log("git push failed: rejected again after the rebase-pull");
            await notifier.NotifyAsync("mf-watch: git push failed", "rejected as non-fast-forward, also after a rebase-pull");
        }
        catch (GitException ex)
        {
            log($"git push failed: {ex.Message}");
            await notifier.NotifyAsync("mf-watch: git push failed", ex.Message);
        }
        return true;
    }

    /// <summary>Poll step 5 (docs/specs/watch/mf-watch.md#one-poll), only when actions.yml exists:
    /// pending requests first (also on an unsynced tree: the human asked), then due scheduled
    /// actions (only on a synced tree), strictly one at a time. Returns whether HEAD moved across
    /// the step, which is the only way an action counts as activity.</summary>
    private async Task<bool> RunActionsAsync(bool synced, CancellationToken cancellationToken)
    {
        NextActionDue = null;
        var file = WatchActions.FilePath(projectRoot);
        if (!File.Exists(file))
            return false;

        var (actions, invalid, error) = WatchActions.Load(projectRoot);
        if (actions is null || invalid.Count > 0)
        {
            var mtime = File.GetLastWriteTimeUtc(file);
            if (mtime != _invalidActionsFileMtime)
            {
                _invalidActionsFileMtime = mtime;
                if (actions is null)
                    log($"actions.yml: {error}; actions skipped");
                foreach (var (name, actionError) in invalid)
                    log($"actions.yml: action '{name}': {actionError}; action skipped");
            }
        }
        else
        {
            _invalidActionsFileMtime = null;
        }

        string? headBefore = null;
        var spawned = false;
        var refusedNow = new HashSet<string>();
        async Task SpawnAsync(string name, string trigger)
        {
            if (!spawned)
            {
                headBefore = await git.HeadAsync();
                spawned = true;
            }
            if (await RunActionAsync(name, trigger))
                refusedNow.Add(name);
        }

        // While one `tree: none` action still runs beside the poll, no other one starts (and never
        // the same one twice): they wait for the next check or poll.
        var treeNone = actions?.Where(a => a.TreeNone).Select(a => a.Name).ToHashSet() ?? [];
        bool WaitsForBeside(string name) => treeNone.Contains(name) && BesideActionRunning;

        var known = actions?.Select(a => a.Name).ToList() ?? [];
        var pending = WatchActions.PendingRequests(projectRoot);
        lock (_gate)
            _undeletedRequests.IntersectWith(pending);
        foreach (var name in pending.OrderBy(n => known.IndexOf(n) is var i and >= 0 ? i : int.MaxValue))
        {
            if (WaitsForBeside(name))
                continue;
            bool undeleted;
            lock (_gate)
                undeleted = _undeletedRequests.Contains(name);
            if (undeleted)
            {
                // Already ran; only its delete failed. Retry the delete, never the run.
                if (TryDeleteRequest(name))
                    lock (_gate)
                        _undeletedRequests.Remove(name);
                continue;
            }
            if (cancellationToken.IsCancellationRequested)
                break;

            if (actions is null)
                log($"[action {name}] request skipped: actions.yml is invalid");
            else if (invalid.Any(i => i.Name == name))
                log($"[action {name}] request skipped: action is invalid in actions.yml");
            else if (!known.Contains(name))
                log($"[action {name}] request skipped: no such action in actions.yml");
            else
                await SpawnAsync(name, "manual");

            if (!TryDeleteRequest(name))
                lock (_gate)
                    _undeletedRequests.Add(name);
        }

        var scheduled = actions?.Where(a => a.IsScheduled).ToList() ?? [];
        if (synced)
        {
            foreach (var action in scheduled)
            {
                if (cancellationToken.IsCancellationRequested)
                    break;
                if (WaitsForBeside(action.Name))
                    continue;
                if (ActionSchedule.IsDue(action, WatchActions.LastSettledAt(projectRoot, action.Name), _startedAt, _clock.UtcNow, _zone))
                    await SpawnAsync(action.Name, "schedule");
            }
        }

        // A due time already past (refused, or skipped on an unsynced tree) waits for the next
        // regular poll: putting it in the minimum would spin the loop.
        var now = _clock.UtcNow;
        NextActionDue = scheduled
            .Where(a => !refusedNow.Contains(a.Name))
            .Select(a => ActionSchedule.NextDue(a, WatchActions.LastSettledAt(projectRoot, a.Name), _startedAt, now, _zone))
            .Where(due => due > now)
            .Min();

        if (!spawned)
            return false;
        var headAfter = await git.HeadAsync();
        return headBefore is not null && headAfter is not null && headBefore != headAfter;
    }

    /// <summary>Spawns `mf-worker action` for one action. Returns true when it refused (exit 3).
    /// No spawn line of its own: the worker prints `started` once past its guards, so a refusal is
    /// exactly one log line, once per action and reason.</summary>
    private async Task<bool> RunActionAsync(string name, string trigger)
    {
        _dispatching = true;
        try
        {
            return (await SpawnActionAsync(name, trigger)).Refused;
        }
        finally
        {
            _dispatching = false;
        }
    }

    /// <summary>The spawn itself, also for an action beside a worker run. Ran is false when the
    /// worker never got to the action: a refusal, or an exit other than 0 and 1.</summary>
    private async Task<(bool Refused, bool Ran)> SpawnActionAsync(string name, string trigger)
    {
        var args = new List<string> { "action", "--project", projectRoot, name, "--trigger", trigger };
        args.AddRange(config.WorkerArgs);

        var result = await processes.RunExecutableAsync(
            config.WorkerCommand, args, projectRoot,
            line =>
            {
                if (!line.StartsWith(RefusedPrefix, StringComparison.Ordinal))
                    log($"[action {name}] {line}");
            },
            config.WorkerTimeout);

        if (!result.TimedOut && result.ExitCode == 3)
        {
            var reason = result.StdOut.Split('\n')
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith(RefusedPrefix, StringComparison.Ordinal))?[RefusedPrefix.Length..]
                ?? "exit 3";
            bool isNew;
            lock (_gate)
            {
                isNew = !_loggedRefusals.TryGetValue(name, out var logged) || logged != reason;
                _loggedRefusals[name] = reason;
            }
            if (isNew)
                log($"[action {name}] refused: {reason}");
            return (true, false);
        }

        lock (_gate)
            _loggedRefusals.Remove(name);
        // A condition skip (exit 0) or condition error (exit 1): the worker's `skipped:` line is
        // already in the log via the output callback.
        var skipped = result.TimedOut ? null : result.StdOut.Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(SkippedPrefix, StringComparison.Ordinal))?[SkippedPrefix.Length..];
        if (skipped is not null && result.ExitCode == 0)
            return (false, true);
        if (skipped is not null && result.ExitCode == 1 && skipped.StartsWith("condition error", StringComparison.Ordinal))
        {
            await notifier.NotifyAsync($"action {name}: condition error", skipped);
            return (false, true);
        }
        if (!result.TimedOut && result.ExitCode == 0)
        {
            log($"[action {name}] finished: ok");
            return (false, true);
        }

        var what = result.TimedOut ? "timed out"
            : result.ExitCode == 1 ? "failed (exit 1)"
            : $"exited {result.ExitCode} — unexpected";
        log($"[action {name}] {what}");
        await notifier.NotifyAsync($"action {name}: failed", $"{what}; see .magnaflow/actions/{name}.log");
        return (false, result.TimedOut || result.ExitCode == 1);
    }

    /// <summary>One look, while a worker run is awaited, for a `tree: none` action to run beside it
    /// (docs/specs/watch/mf-watch.md#beside-a-worker-run): a pending request first, then (only when
    /// <paramref name="checkDue"/>) a due scheduled one. Starts at most one and never waits for it.
    /// Returns true when the schedule was looked at and nothing was left to start, so the caller
    /// can wait a full interval before looking again. Actions in <paramref name="notAgain"/> ended
    /// without running during this worker run and wait for the next regular poll.</summary>
    private bool StartBesideAction(bool checkDue, HashSet<string> notAgain)
    {
        if (BesideActionRunning || !File.Exists(WatchActions.FilePath(projectRoot)))
            return false;

        List<string> pending;
        HashSet<string> skip;
        lock (_gate)
        {
            skip = [.. notAgain];
            pending = [.. WatchActions.PendingRequests(projectRoot).Where(n => !_undeletedRequests.Contains(n) && !skip.Contains(n))];
        }
        if (pending.Count == 0 && !checkDue)
            return false;

        var actions = WatchActions.Load(projectRoot).Actions?.Where(a => a.TreeNone).ToList() ?? [];
        if (actions.FirstOrDefault(a => pending.Contains(a.Name)) is { } requested)
        {
            Start(requested.Name, "manual");
            return false;
        }
        if (!checkDue)
            return false;

        var due = actions.FirstOrDefault(a => a.IsScheduled && !skip.Contains(a.Name)
            && ActionSchedule.IsDue(a, WatchActions.LastSettledAt(projectRoot, a.Name), _startedAt, _clock.UtcNow, _zone));
        if (due is null)
            return true;
        Start(due.Name, "schedule");
        return false;

        void Start(string name, string trigger)
        {
            _besideActionName = name;
            _besideAction = RunBesideAsync(name, trigger, notAgain);
        }
    }

    /// <summary>The whole life of one action beside the poll: the spawn, its outcome (logged and
    /// notified as in the poll), and for a request the delete of its file. Never throws: nobody
    /// may be awaiting it.</summary>
    private async Task RunBesideAsync(string name, string trigger, HashSet<string> notAgain)
    {
        var ran = false;
        try
        {
            ran = (await SpawnActionAsync(name, trigger)).Ran;
        }
        catch (Exception ex)
        {
            log($"[action {name}] could not be run: {ex.Message}");
        }

        lock (_gate)
        {
            // Not past the worker's checks (an exit 2, say): no tight loop beside this run.
            if (!ran)
                notAgain.Add(name);
            if (trigger == "manual" && !TryDeleteRequest(name))
                _undeletedRequests.Add(name);
        }
    }

    private bool TryDeleteRequest(string name)
    {
        try
        {
            File.Delete(WatchActions.RequestPath(projectRoot, name));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // still held open by its writer: the next poll retries the delete
        }
    }

    /// <summary>Poll step 3: asks the worker to set back every `running` command not asked about
    /// yet. Returns true when one is `ready` again, so the caller scans the lane once more.
    /// mf-watch decides nothing itself and reads no state.yml: the exit code is the answer.</summary>
    private async Task<bool> RecoverInterruptedAsync(IReadOnlyList<ScannedCommand> commands, CancellationToken cancellationToken)
    {
        var setBack = false;
        foreach (var cmd in commands)
        {
            if (cancellationToken.IsCancellationRequested)
                break; // shutdown: nothing new is started; the next instance asks
            if (!cmd.IsRunning || !_recoverTried.Add(cmd.Id))
                continue;
            setBack |= await RecoverOneAsync(cmd);
        }
        return setBack;
    }

    /// <summary>Spawns `mf-worker recover` for one command (docs/specs/worker/recover.md) and tells
    /// the human what came of it. Returns true when the command was set back to `ready`.</summary>
    private async Task<bool> RecoverOneAsync(ScannedCommand cmd)
    {
        var title = cmd.Title ?? cmd.Id;
        log($"[{cmd.Id}] found 'running' with no run in flight — recovering");

        var args = new List<string> { "recover", "--project", projectRoot, cmd.Id };
        args.AddRange(config.WorkerArgs);

        ProcessResult result;
        _dispatching = true; // at max_attempts the worker runs `mf-run start` and the after-run hook
        try
        {
            result = await processes.RunExecutableAsync(
                config.WorkerCommand, args, projectRoot,
                line => log($"[{cmd.Id}] {line}"), config.WorkerTimeout);
        }
        finally
        {
            _dispatching = false;
        }

        var lines = result.StdOut.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (!result.TimedOut && result.ExitCode == 0)
        {
            // The worker's last line says how many attempts are used.
            var idPrefix = $"[{cmd.Id}] ";
            var last = lines.LastOrDefault() ?? "interrupted run set back to ready";
            if (last.StartsWith(idPrefix, StringComparison.Ordinal))
                last = last[idPrefix.Length..];
            await notifier.NotifyAsync($"{cmd.Id}: interrupted, queued again", last);
            return true;
        }
        if (!result.TimedOut && result.ExitCode == 1)
        {
            log($"[{cmd.Id}] interrupted and out of attempts; status is now 'aborted'");
            await notifier.NotifyAsync($"{cmd.Id}: aborted", $"{title} finished (aborted)");
            return false;
        }
        if (!result.TimedOut && result.ExitCode == 3)
        {
            var reason = lines.FirstOrDefault(l => l.StartsWith(RefusedPrefix, StringComparison.Ordinal))?[RefusedPrefix.Length..]
                ?? "the worker refused to set it back (exit 3)";
            log($"[{cmd.Id}] stays 'running': {reason}");
            await notifier.NotifyAsync($"{cmd.Id}: stale running", reason);
            return false;
        }

        var what = result.TimedOut ? "timed out" : $"exited {result.ExitCode}";
        log($"[{cmd.Id}] recover {what} — unexpected");
        await notifier.NotifyAsync($"{cmd.Id}: error", $"recover {what}; the command may still be 'running' — inspect manually");
        return false;
    }

    // Deliberately no cancellation token: shutdown stops the loop (no new dispatch, no new poll),
    // never the in-flight worker — worker_timeout_minutes is its only bound.
    // The token only stops new actions from starting beside the run.
    private async Task RunOneAsync(ScannedCommand cmd, CancellationToken cancellationToken)
    {
        var title = cmd.Title ?? cmd.Id;
        log($"[{cmd.Id}] spawning worker");
        _recoverTried.Remove(cmd.Id); // a new run: if it is interrupted too, that is asked about again

        var args = new List<string> { "run", "--project", projectRoot, cmd.Id };
        args.AddRange(config.WorkerArgs);

        ProcessResult result;
        _dispatching = true;
        try
        {
            var worker = processes.RunExecutableAsync(
                config.WorkerCommand, args, projectRoot,
                line => log($"[{cmd.Id}] {line}"), config.WorkerTimeout);

            // While the worker runs: `tree: none` actions, one at a time, beside it. Requests are
            // looked for every slice, due schedules at the start and then every interval_min.
            var notAgain = new HashSet<string>();
            DateTimeOffset? dueCheckedAt = null;
            while (!worker.IsCompleted)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    var checkDue = dueCheckedAt is not { } at || _clock.UtcNow - at >= config.IntervalMin;
                    if (StartBesideAction(checkDue, notAgain))
                        dueCheckedAt = _clock.UtcNow;
                }
                await Task.WhenAny(worker, Task.Delay(_besideSlice));
            }
            result = await worker;
        }
        finally
        {
            _dispatching = false;
        }

        var after = PromptStatusScanner.ReadStatus(cmd.FilePath);

        if (result.ExitCode is 0 or 1 && after is "questions" or "done" or "aborted")
        {
            log($"[{cmd.Id}] worker finished (exit {result.ExitCode}); status is now '{after}'");
            if (after == "questions")
                await notifier.NotifyAsync($"{cmd.Id}: questions", $"{title} raised questions and needs a human answer");
            else
                await notifier.NotifyAsync($"{cmd.Id}: {after}", $"{title} finished ({after})");
            return;
        }

        var reason = result.TimedOut ? "timed out" : $"exited {result.ExitCode}";
        log($"[{cmd.Id}] worker {reason}; status is '{after ?? "<unreadable>"}' — unexpected");
        await notifier.NotifyAsync($"{cmd.Id}: error", $"worker {reason}; status is '{after ?? "<unreadable>"}' — inspect manually");
    }
}

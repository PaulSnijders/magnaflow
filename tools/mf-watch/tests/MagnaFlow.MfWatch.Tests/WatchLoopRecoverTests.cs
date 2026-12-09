using MagnaFlow.MfWatch.Config;
using MagnaFlow.MfWatch.Infrastructure;
using MagnaFlow.MfWatch.Watch;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>Poll step 3 (docs/specs/watch/mf-watch.md#one-poll): a `running` command at a scan
/// makes mf-watch ask the worker to recover it. The fake worker answers like `mf-worker recover`.</summary>
public class WatchLoopRecoverTests : IDisposable
{
    private const string Id = "0001-stuck";

    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly List<string> _log = [];

    public void Dispose() => _project.Dispose();

    private WatchLoop Loop(bool gitSync = false, string[]? workerArgs = null) =>
        new(new WatchConfig { GitSync = gitSync, WorkerArgs = workerArgs ?? [] },
            _git, _processes, _project.Root, _log.Add, _notifier);

    private List<string> Verbs => [.. _processes.ExecutableCalls.Select(c => $"{c.Arguments[0]} {c.Arguments[3]}")];

    private void SetStatus(string status, string id = Id) =>
        File.WriteAllText(_project.CmdPath(id), TempProject.CmdMarkdown(status: status, title: "Stuck one"));

    /// <summary>A worker whose `recover` answers with this exit code and stdout, and whose `run`
    /// ends the command as given.</summary>
    private void Worker(int recoverExit, string recoverStdOut = "", string runLeaves = "done", bool recoverTimesOut = false) =>
        _processes.OnRunExecutable = (_, args) =>
        {
            if (args[0] == "recover")
            {
                if (recoverExit == 0) SetStatus("ready", args[3]);
                if (recoverExit == 1) SetStatus("aborted", args[3]);
                return new ProcessResult(recoverTimesOut ? -1 : recoverExit, recoverStdOut, "", recoverTimesOut);
            }
            SetStatus(runLeaves, args[3]);
            return new ProcessResult(0, "", "", false);
        };

    [Fact]
    public async Task ARunningCommand_SpawnsRecoverOnce_WithTheWorkerArgsAndTimeout()
    {
        _project.WriteCmd(Id, status: "running");
        Worker(recoverExit: 3, "refused: the working tree has changes (4 paths)\n");

        await Loop(workerArgs: ["--verbose"]).PollOnceAsync();

        var call = Assert.Single(_processes.ExecutableCalls);
        Assert.Equal("mf-worker", call.Executable);
        Assert.Equal(["recover", "--project", _project.Root, Id, "--verbose"], call.Arguments);
        Assert.Contains("[0001-stuck] found 'running' with no run in flight — recovering", _log);
    }

    [Fact]
    public async Task ExitZero_NotifiesQueuedAgain_IsActivity_AndTheCommandIsDispatchedInTheSamePoll()
    {
        _project.WriteCmd(Id, status: "running", title: "Stuck one");
        Worker(recoverExit: 0, "[0001-stuck] pushing main to origin\n[0001-stuck] interrupted run set back to ready (attempt 1/3 used)\n");

        var activity = await Loop().PollOnceAsync();

        Assert.True(activity);
        Assert.Equal(["recover 0001-stuck", "run 0001-stuck"], Verbs);
        Assert.Equal(
            [("0001-stuck: interrupted, queued again", "interrupted run set back to ready (attempt 1/3 used)"),
             ("0001-stuck: done", "Stuck one finished (done)")],
            _notifier.Notifications);
    }

    [Fact]
    public async Task ExitZero_TheRecoveredCommandKeepsItsPlaceInTheQueue()
    {
        _project.WriteCmd("0001-first", status: "ready");
        _project.WriteCmd("0002-stuck", status: "running");
        _project.WriteCmd("0003-last", status: "ready");
        Worker(recoverExit: 0, "[0002-stuck] interrupted run set back to ready (attempt 1/3 used)\n");

        await Loop().PollOnceAsync();

        Assert.Equal(["recover 0002-stuck", "run 0001-first", "run 0002-stuck", "run 0003-last"], Verbs);
    }

    [Fact]
    public async Task ExitOne_NotifiesAbortedAsAfterARun()
    {
        _project.WriteCmd(Id, status: "running", title: "Stuck one");
        Worker(recoverExit: 1, "[0001-stuck] interrupted 3 times: aborted\n");

        var activity = await Loop().PollOnceAsync();

        Assert.False(activity);
        Assert.Equal(["recover 0001-stuck"], Verbs);
        Assert.Equal([("0001-stuck: aborted", "Stuck one finished (aborted)")], _notifier.Notifications);
    }

    [Fact]
    public async Task ExitThree_NotifiesStaleRunningOnceWithTheReason_AndIsNotTriedOnTheNextPoll()
    {
        _project.WriteCmd(Id, status: "running");
        Worker(recoverExit: 3, "refused: the working tree has changes (4 paths)\n");
        var loop = Loop();

        var activity = await loop.PollOnceAsync();
        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.False(activity);
        Assert.Equal(["recover 0001-stuck"], Verbs);
        Assert.Equal([("0001-stuck: stale running", "the working tree has changes (4 paths)")], _notifier.Notifications);
    }

    [Theory]
    [InlineData(4, false, "recover exited 4")]
    [InlineData(2, false, "recover exited 2")]
    [InlineData(0, true, "recover timed out")]
    public async Task AnythingElse_IsAnError(int exit, bool timedOut, string what)
    {
        _project.WriteCmd(Id, status: "running");
        Worker(recoverExit: exit, recoverTimesOut: timedOut);
        if (timedOut)
            _processes.OnRunExecutable = (_, _) => new ProcessResult(-1, "", "", true);
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        var notification = Assert.Single(_notifier.Notifications);
        Assert.Equal("0001-stuck: error", notification.Title);
        Assert.StartsWith(what, notification.Message);
        Assert.Single(_processes.ExecutableCalls); // once per interruption, also after an error
    }

    [Fact]
    public async Task AfterADispatchOfThatId_ItIsTriedAgain()
    {
        // Refused once. Then a human sets it back by hand; mf-watch dispatches it; that run is
        // interrupted too and leaves `running` again: a new interruption, so recover is asked again.
        _project.WriteCmd(Id, status: "running");
        Worker(recoverExit: 3, "refused: the working tree has changes (1 path)\n", runLeaves: "running");
        var loop = Loop();

        await loop.PollOnceAsync();
        Assert.Equal(["recover 0001-stuck"], Verbs);

        SetStatus("ready");
        await loop.PollOnceAsync();

        Assert.Equal(["recover 0001-stuck", "run 0001-stuck", "recover 0001-stuck"], Verbs);
        Assert.Equal(
            ["0001-stuck: stale running", "0001-stuck: error", "0001-stuck: stale running"],
            _notifier.Notifications.Select(n => n.Title));

        await loop.PollOnceAsync(); // and again only once
        Assert.Equal(3, _processes.ExecutableCalls.Count);
    }

    [Fact]
    public async Task ARunThatKeepsBeingInterrupted_IsNotDispatchedTwiceInOnePoll()
    {
        _project.WriteCmd(Id, status: "ready");
        Worker(recoverExit: 0, "[0001-stuck] interrupted run set back to ready (attempt 1/3 used)\n", runLeaves: "running");

        await Loop().PollOnceAsync();

        // run (left running) -> recover (ready again) -> not run again in this poll.
        Assert.Equal(["run 0001-stuck", "recover 0001-stuck"], Verbs);
    }

    [Fact]
    public async Task AFailedPull_SpawnsNothing_AndTheFirstSyncedPollTriesIt()
    {
        _project.WriteCmd(Id, status: "running");
        Worker(recoverExit: 0, "[0001-stuck] interrupted run set back to ready (attempt 1/3 used)\n");
        _git.PullFails = true;
        var loop = Loop(gitSync: true);

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Empty(_processes.ExecutableCalls);
        Assert.DoesNotContain(_notifier.Notifications, n => n.Title.StartsWith(Id));

        _git.PullFails = false;
        await loop.PollOnceAsync();

        Assert.Equal(["recover 0001-stuck", "run 0001-stuck"], Verbs);
    }

    [Fact]
    public async Task AfterShutdownWasRequested_NoRecoverIsStarted()
    {
        _project.WriteCmd(Id, status: "running");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Loop().PollOnceAsync(cts.Token);

        Assert.Empty(_processes.ExecutableCalls);
    }

    [Fact]
    public async Task MfWatchWritesNothingInTheLane()
    {
        var path = _project.WriteCmd(Id, status: "running");
        var before = File.ReadAllText(path);
        _processes.OnRunExecutable = (_, _) => new ProcessResult(3, "refused: 0001-stuck was not claimed by a worker on this machine\n", "", false);

        await Loop().PollOnceAsync();

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal([Path.GetFileName(path)], Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName));
        Assert.Equal("0001-stuck was not claimed by a worker on this machine", _notifier.Notifications.Single().Message);
    }
}

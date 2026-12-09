using MagnaFlow.MfWatch.Actions;
using MagnaFlow.MfWatch.Config;
using MagnaFlow.MfWatch.Infrastructure;
using MagnaFlow.MfWatch.Polling;
using MagnaFlow.MfWatch.Watch;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>`tree: none` actions beside a worker run (docs/specs/watch/mf-watch.md#beside-a-worker-run).
/// The fake worker run and the fake actions stay in flight until the test completes them.</summary>
public class WatchLoopBesideTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly FakeClock _clock = new();
    private readonly List<string> _log = [];
    private readonly List<string> _events = [];

    /// <summary>The worker runs in flight, in start order; completing one ends that run.</summary>
    private readonly List<(string Id, TaskCompletionSource<ProcessResult> Done)> _workers = [];

    /// <summary>The actions in flight; completing one ends it (and records a run unless told otherwise).</summary>
    private readonly Dictionary<string, TaskCompletionSource<ProcessResult>> _actions = [];

    public WatchLoopBesideTests()
    {
        _processes.OnRunExecutableAsync = (_, args) =>
        {
            var done = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_events)
            {
                if (args[0] == "run")
                {
                    _events.Add($"run {args[3]}");
                    _workers.Add((args[3], done));
                }
                else
                {
                    _events.Add($"action {args[3]} {args[5]}");
                    _actions[args[3]] = done;
                }
            }
            return done.Task;
        };
    }

    public void Dispose() => _project.Dispose();

    private WatchLoop Loop() =>
        new(new WatchConfig(), _git, _processes, _project.Root, line => { lock (_log) _log.Add(line); }, _notifier, _clock,
            TimeZoneInfo.Utc, besideSlice: TimeSpan.FromMilliseconds(5));

    private void WriteActions(string yaml) => _project.WriteFile(".magnaflow/actions.yml", yaml);

    private List<string> Events()
    {
        lock (_events) return [.. _events];
    }

    private async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"timed out; events: {string.Join(", ", Events())}");
            await Task.Delay(5);
        }
    }

    private Task UntilEvent(string e) => Until(() => Events().Contains(e));

    private void FinishWorker(int index = 0)
    {
        (string Id, TaskCompletionSource<ProcessResult> Done) worker;
        lock (_events) worker = _workers[index];
        File.WriteAllText(_project.CmdPath(worker.Id), TempProject.CmdMarkdown(status: "done"));
        worker.Done.SetResult(new ProcessResult(0, "", "", false));
    }

    private void FinishAction(string name, int exitCode = 0, bool record = true)
    {
        if (record)
            _project.WriteFile($".magnaflow/actions/{name}.last.yml", $"run_at: {_clock.UtcNow:yyyy-MM-ddTHH:mm:sszzz}\nresult: ok\n");
        TaskCompletionSource<ProcessResult> done;
        lock (_events)
        {
            done = _actions[name];
            _actions.Remove(name);
        }
        done.SetResult(new ProcessResult(exitCode, "", "", false));
    }

    private const string Mixed = """
        actions:
          gate:
            script: tools/gate
            every_minutes: 5
            tree: none
          board:
            script: tools/board
            every_minutes: 5
        """;

    [Fact]
    public async Task A_due_tree_none_action_starts_during_a_worker_run_and_another_action_does_not()
    {
        _project.WriteCmd("0001-a");
        WriteActions(Mixed);

        var poll = Loop().PollOnceAsync();
        await UntilEvent("action gate schedule");

        Assert.Equal(["run 0001-a", "action gate schedule"], Events()); // board waits for the poll
        Assert.False(poll.IsCompleted);

        FinishAction("gate");
        await Task.Delay(50);
        Assert.Equal(["run 0001-a", "action gate schedule"], Events()); // not due again, and board still waits

        FinishWorker();
        await UntilEvent("action board schedule"); // step 5 of the poll, after the run
        FinishAction("board");
        await poll.WaitAsync(Patience);
    }

    [Fact]
    public async Task Two_due_tree_none_actions_run_one_after_the_other()
    {
        _project.WriteCmd("0001-a");
        WriteActions("""
            actions:
              one:
                script: tools/one
                every_minutes: 5
                tree: none
              two:
                script: tools/two
                every_minutes: 5
                tree: none
            """);

        var poll = Loop().PollOnceAsync();
        await UntilEvent("action one schedule");
        await Task.Delay(50);
        Assert.Equal(["run 0001-a", "action one schedule"], Events());

        FinishAction("one");
        await UntilEvent("action two schedule"); // at once, not an interval later
        FinishAction("two");
        FinishWorker();
        await poll.WaitAsync(Patience);

        Assert.Equal(["run 0001-a", "action one schedule", "action two schedule"], Events());
    }

    [Fact]
    public async Task The_worker_run_ending_first_does_not_block_the_poll()
    {
        _project.WriteCmd("0001-a");
        _project.WriteCmd("0002-b");
        WriteActions(Mixed);

        var loop = Loop();
        var poll = loop.PollOnceAsync();
        await UntilEvent("action gate schedule");

        FinishWorker(0);
        await UntilEvent("run 0002-b"); // the poll went on while gate still runs
        FinishWorker(1);
        await UntilEvent("action board schedule"); // step 5 runs the others, and leaves gate alone
        FinishAction("board");
        await poll.WaitAsync(Patience);

        Assert.Equal(["run 0001-a", "action gate schedule", "run 0002-b", "action board schedule"], Events());
        Assert.True(loop.IsDispatching); // gate is still in flight
        FinishAction("gate");
        await Until(() => !loop.IsDispatching);
    }

    [Fact]
    public async Task A_request_for_a_tree_none_action_runs_during_the_worker_run_and_other_requests_wait()
    {
        _project.WriteCmd("0001-a");
        WriteActions("""
            actions:
              gate:
                script: tools/gate
                tree: none
              fix:
                prompt: fix it
            """);

        var poll = Loop().PollOnceAsync();
        await UntilEvent("run 0001-a");
        _project.WriteFile(".magnaflow/actions/gate.request", "");
        _project.WriteFile(".magnaflow/actions/fix.request", "");

        await UntilEvent("action gate manual");
        Assert.True(File.Exists(WatchActions.RequestPath(_project.Root, "gate"))); // queued until it is done
        FinishAction("gate");
        await Until(() => !File.Exists(WatchActions.RequestPath(_project.Root, "gate")));
        Assert.DoesNotContain("action fix manual", Events());

        FinishWorker();
        await UntilEvent("action fix manual");
        FinishAction("fix");
        await poll.WaitAsync(Patience);

        Assert.Equal(["run 0001-a", "action gate manual", "action fix manual"], Events());
    }

    [Fact]
    public async Task An_action_the_worker_did_not_run_is_not_retried_during_the_same_worker_run()
    {
        _project.WriteCmd("0001-a");
        WriteActions(Mixed);

        var poll = Loop().PollOnceAsync();
        await UntilEvent("action gate schedule");
        FinishAction("gate", exitCode: 2, record: false); // still due, e.g. its profile is not read
        await Task.Delay(100);

        Assert.Equal(["run 0001-a", "action gate schedule"], Events());

        FinishWorker();
        await Until(() => Events().Count(e => e == "action gate schedule") == 2); // the regular poll retries
        FinishAction("gate");
        await UntilEvent("action board schedule");
        FinishAction("board");
        await poll.WaitAsync(Patience);
    }

    [Fact]
    public async Task Shutdown_starts_no_new_action_and_waits_for_the_one_in_flight()
    {
        _project.WriteCmd("0001-a");
        WriteActions("""
            actions:
              one:
                script: tools/one
                every_minutes: 5
                tree: none
              two:
                script: tools/two
                every_minutes: 5
                tree: none
            """);
        using var cts = new CancellationTokenSource();
        var scheduler = new BackoffScheduler(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), _clock);

        var run = Loop().RunAsync(scheduler, once: false, cts.Token);
        await UntilEvent("action one schedule");
        cts.Cancel();
        FinishWorker();
        await Until(() => { lock (_log) return _log.Contains("waiting for action one to finish"); });
        Assert.False(run.IsCompleted);

        FinishAction("one");
        await run.WaitAsync(Patience);

        Assert.Equal(["run 0001-a", "action one schedule"], Events()); // two never started
    }
}

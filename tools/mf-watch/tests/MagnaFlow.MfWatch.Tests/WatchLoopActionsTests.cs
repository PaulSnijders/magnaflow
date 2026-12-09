using MagnaFlow.MfWatch.Actions;
using MagnaFlow.MfWatch.Config;
using MagnaFlow.MfWatch.Infrastructure;
using MagnaFlow.MfWatch.Watch;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>Poll step 5: project actions (docs/specs/watch/mf-watch.md#one-poll).</summary>
public class WatchLoopActionsTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly FakeClock _clock = new();
    private readonly List<string> _log = [];

    /// <summary>Everything in order: pulls, pushes (from the fake git) and spawns.</summary>
    private readonly List<string> _events = [];

    /// <summary>Per action name: what the fake worker answers. Default: exit 0, and it records a run.</summary>
    private readonly Dictionary<string, Func<ProcessResult>> _actionResults = [];

    public WatchLoopActionsTests()
    {
        _git.Operations = _events;
        _processes.OnRunExecutable = (_, args) =>
        {
            if (args[0] == "run")
            {
                _events.Add($"run {args[3]}");
                File.WriteAllText(_project.CmdPath(args[3]), TempProject.CmdMarkdown(status: "done"));
                return new ProcessResult(0, "", "", false);
            }
            var name = args[3];
            _events.Add($"action {name} {args[5]}");
            if (_actionResults.TryGetValue(name, out var result))
                return result();
            RecordRun(name, _clock.UtcNow);
            return new ProcessResult(0, "", "", false);
        };
    }

    public void Dispose() => _project.Dispose();

    private WatchLoop Loop(bool gitSync = false) =>
        new(new WatchConfig { GitSync = gitSync }, _git, _processes, _project.Root, _log.Add, _notifier, _clock, TimeZoneInfo.Utc);

    private void WriteActions(string yaml) => _project.WriteFile(".magnaflow/actions.yml", yaml);

    private void Request(string name) => _project.WriteFile($".magnaflow/actions/{name}.request", "");

    private bool RequestExists(string name) => File.Exists(WatchActions.RequestPath(_project.Root, name));

    private void RecordRun(string name, DateTimeOffset at) =>
        _project.WriteFile($".magnaflow/actions/{name}.last.yml", $"run_at: {at:yyyy-MM-ddTHH:mm:sszzz}\nresult: ok\n");

    private static ProcessResult Refused(string reason) => new(3, $"refused: {reason}\n", "", false);

    private const string Board = """
        actions:
          board:
            script: tools/board
            every_minutes: 10
          fix:
            prompt: fix it
        """;

    [Fact]
    public async Task Without_actions_yml_the_poll_is_as_before()
    {
        _project.WriteCmd("0001-a");
        Request("fix"); // a stray request without actions.yml is left alone

        var loop = Loop(gitSync: true);
        await loop.PollOnceAsync();

        Assert.Equal(["pull (brought-commits=False)", "run 0001-a", "push", "pull (brought-commits=False)", "push"], _events);
        Assert.Null(loop.NextActionDue);
        Assert.Equal(TimeSpan.FromMinutes(7), loop.SleepFor(TimeSpan.FromMinutes(7)));
        Assert.Equal(0, _git.HeadReads);
        Assert.DoesNotContain(_log, l => l.Contains("action"));
        Assert.True(RequestExists("fix"));
    }

    [Fact]
    public async Task Requests_run_before_scheduled_ones_after_dispatch_and_before_the_push()
    {
        WriteActions(Board);
        _project.WriteCmd("0001-a");
        Request("fix");

        await Loop(gitSync: true).PollOnceAsync();

        Assert.Equal(["pull (brought-commits=False)", "run 0001-a", "push", "pull (brought-commits=False)",
            "action fix manual", "action board schedule", "push"], _events);
        Assert.False(RequestExists("fix"));
        var call = _processes.ExecutableCalls.First(c => c.Arguments[0] == "action");
        Assert.Equal(["action", "--project", _project.Root, "fix", "--trigger", "manual"], call.Arguments);
    }

    [Fact]
    public async Task After_a_failed_pull_a_request_runs_but_a_scheduled_action_does_not()
    {
        WriteActions(Board);
        Request("fix");
        _git.PullFails = true;

        var loop = Loop(gitSync: true);
        await loop.PollOnceAsync();

        Assert.Equal(["pull (failed)", "action fix manual"], _events);
        // The due board action waits for a synced poll; it does not cut the sleep to nothing.
        Assert.Null(loop.NextActionDue);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(2)]
    public async Task The_request_is_deleted_whatever_the_outcome(int exit)
    {
        WriteActions(Board);
        Request("fix");
        _actionResults["fix"] = () => exit == 3 ? Refused("the working tree is dirty") : new ProcessResult(exit, "", "", false);

        await Loop().PollOnceAsync();

        Assert.False(RequestExists("fix"));
    }

    [Fact]
    public async Task A_request_for_an_unknown_action_is_deleted_and_logged()
    {
        WriteActions(Board);
        Request("ghost");

        await Loop().PollOnceAsync();

        Assert.False(RequestExists("ghost"));
        Assert.DoesNotContain(_events, e => e.StartsWith("action ghost"));
        Assert.Contains("[action ghost] request skipped: no such action in actions.yml", _log);
    }

    [Fact]
    public async Task A_scheduled_action_runs_when_due_and_cuts_the_sleep_to_its_next_due_time()
    {
        WriteActions(Board);
        var loop = Loop();

        await loop.PollOnceAsync();
        Assert.Equal(["action board schedule"], _events);
        Assert.Equal(_clock.UtcNow.AddMinutes(10), loop.NextActionDue);
        Assert.Equal(TimeSpan.FromMinutes(10), loop.SleepFor(TimeSpan.FromMinutes(15)));
        Assert.Equal(TimeSpan.FromMinutes(1), loop.SleepFor(TimeSpan.FromMinutes(1)));

        _clock.Advance(TimeSpan.FromMinutes(4));
        await loop.PollOnceAsync();
        Assert.Single(_events); // not due yet
        Assert.Equal(TimeSpan.FromMinutes(6), loop.SleepFor(TimeSpan.FromMinutes(15)));

        _clock.Advance(TimeSpan.FromMinutes(6));
        await loop.PollOnceAsync();
        Assert.Equal(2, _events.Count);
    }

    [Fact]
    public async Task A_refused_action_does_not_shorten_the_sleep_and_its_refusal_is_logged_once()
    {
        WriteActions(Board);
        _actionResults["board"] = () => Refused("the working tree is dirty");
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Equal(2, _events.Count); // retried at the next regular poll
        Assert.Null(loop.NextActionDue);
        Assert.Equal(TimeSpan.FromMinutes(15), loop.SleepFor(TimeSpan.FromMinutes(15)));
        Assert.Single(_log, l => l == "[action board] refused: the working tree is dirty");
        Assert.Empty(_notifier.Notifications);

        _actionResults["board"] = () => Refused("a command is running (0001-a)");
        await loop.PollOnceAsync();
        Assert.Contains("[action board] refused: a command is running (0001-a)", _log);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(-1, true)]
    public async Task A_failed_or_unexpected_exit_is_notified(int exit, bool timedOut)
    {
        WriteActions(Board);
        Request("fix");
        _actionResults["fix"] = () => new ProcessResult(exit, "", "", timedOut);

        await Loop().PollOnceAsync();

        Assert.Contains(_notifier.Notifications, n => n.Title == "action fix: failed");
    }

    [Fact]
    public async Task A_condition_skip_is_no_notification_and_no_activity()
    {
        WriteActions(Board);
        _actionResults["board"] = () => new ProcessResult(0, "skipped: condition\n", "", false);

        var activity = await Loop().PollOnceAsync();

        Assert.Equal(["action board schedule"], _events);
        Assert.False(activity);
        Assert.Empty(_notifier.Notifications);
        Assert.DoesNotContain(_log, l => l.Contains("finished"));
    }

    [Fact]
    public async Task A_condition_error_notifies_condition_error_not_failed()
    {
        WriteActions(Board);
        _actionResults["board"] = () => new ProcessResult(1, "skipped: condition error (exit 2)\n", "", false);

        await Loop().PollOnceAsync();

        Assert.Equal([("action board: condition error", "condition error (exit 2)")], _notifier.Notifications);
        Assert.DoesNotContain(_log, l => l.Contains("failed"));
    }

    [Fact]
    public async Task An_invalid_condition_skips_that_action_with_one_log_line()
    {
        WriteActions("actions:\n  dream:\n    prompt: x\n    condition: tools/check\n");
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Empty(_events);
        Assert.Single(_log, l => l == "actions.yml: action 'dream': condition needs every_minutes, at or cron (only a scheduled run evaluates it); action skipped");
    }

    [Fact]
    public async Task A_profile_on_a_script_action_skips_it_and_one_on_a_prompt_action_is_fine()
    {
        WriteActions("actions:\n  bad:\n    script: tools/x\n    profile: gate\n  gate:\n    prompt: Judge.\n    profile: gate\n");

        await Loop().PollOnceAsync();

        Assert.Single(_log, l => l == "actions.yml: action 'bad': profile is only for a prompt action; action skipped");
        Assert.DoesNotContain(_log, l => l.Contains("action 'gate'"));
    }

    [Fact]
    public async Task A_wrong_tree_value_or_a_tree_none_prompt_without_a_profile_skips_the_action()
    {
        WriteActions("actions:\n  odd:\n    script: tools/x\n    tree: clean\n  bare:\n    prompt: Judge.\n    tree: none\n  gate:\n    prompt: Judge.\n    profile: gate\n    tree: none\n");

        await Loop().PollOnceAsync();

        Assert.Single(_log, l => l == "actions.yml: action 'odd': tree 'clean' must be none (or left out); action skipped");
        Assert.Single(_log, l => l == "actions.yml: action 'bare': tree none on a prompt action needs a profile with access: read; action skipped");
        Assert.DoesNotContain(_log, l => l.Contains("action 'gate'"));
    }

    [Fact]
    public async Task Without_a_worker_run_a_tree_none_action_runs_in_the_poll_like_any_other()
    {
        WriteActions("actions:\n  gate:\n    script: tools/gate\n    every_minutes: 5\n    tree: none\n");

        await Loop().PollOnceAsync();

        Assert.Equal(["action gate schedule"], _events);
    }

    [Fact]
    public async Task A_bad_cron_skips_only_that_action_logged_once_per_edit()
    {
        WriteActions("actions:\n  nightly:\n    script: tools/n\n    at: \"00:30\"\n  weekly:\n    script: tools/w\n    cron: \"0 4 * * 9\"\n");
        var loop = Loop();

        await loop.PollOnceAsync();
        _clock.Advance(TimeSpan.FromMinutes(31));
        await loop.PollOnceAsync();

        Assert.Equal(["action nightly schedule"], _events);
        Assert.Single(_log, l => l == "actions.yml: action 'weekly': cron '0 4 * * 9': day-of-week 9 is out of range 0-7; action skipped");
        Assert.DoesNotContain(_log, l => l.EndsWith("; actions skipped"));
    }

    [Theory]
    [InlineData("    script: tools/n\n    prompt: x\n", "script/prompt are both set (set exactly one)")]
    [InlineData("    description: nothing to run\n", "script/prompt is missing (set exactly one)")]
    [InlineData("    script: tools/n\n    timeout_minutes: 0\n", "timeout_minutes must be a positive integer")]
    public async Task An_action_the_worker_would_refuse_is_skipped_not_spawned(string body, string error)
    {
        WriteActions($"actions:\n  nightly:\n{body}    at: \"00:30\"\n  good:\n    script: tools/g\n    at: \"00:30\"\n");
        var loop = Loop();

        _clock.Advance(TimeSpan.FromMinutes(31));
        await loop.PollOnceAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await loop.PollOnceAsync();

        Assert.Equal(["action good schedule"], _events);
        Assert.Single(_log, l => l == $"actions.yml: action 'nightly': {error}; action skipped");
        Assert.Empty(_notifier.Notifications);
    }

    [Fact]
    public async Task A_request_for_an_invalid_action_is_deleted_and_logged_skipped()
    {
        WriteActions("actions:\n  fix:\n    prompt: x\n  bad:\n    prompt: y\n    at: \"02:00\"\n    cron: \"0 4 * * 0\"\n");
        Request("bad");

        await Loop().PollOnceAsync();

        Assert.Empty(_events);
        Assert.False(RequestExists("bad"));
        Assert.Contains("[action bad] request skipped: action is invalid in actions.yml", _log);
        Assert.Contains("actions.yml: action 'bad': schedule sets at, cron; set at most one of every_minutes, at and cron; action skipped", _log);
    }

    [Fact]
    public async Task A_cron_action_runs_at_its_match()
    {
        // The fake clock starts Friday 2026-07-10 00:00 UTC; every Friday 00:15.
        WriteActions("actions:\n  weekly:\n    script: tools/w\n    cron: \"15 0 * * fri\"\n");
        var loop = Loop();

        await loop.PollOnceAsync();
        Assert.Equal(_clock.UtcNow.AddMinutes(15), loop.NextActionDue);
        _clock.Advance(TimeSpan.FromMinutes(15));
        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Equal(["action weekly schedule"], _events);
        Assert.Equal(_clock.UtcNow.AddDays(7), loop.NextActionDue);
    }

    [Fact]
    public async Task An_action_that_moved_head_is_activity()
    {
        WriteActions("actions:\n  fix:\n    prompt: x\n");
        Request("fix");
        _actionResults["fix"] = () => { _git.Head = "h1"; return new ProcessResult(0, "", "", false); };

        Assert.True(await Loop().PollOnceAsync());
    }

    [Fact]
    public async Task An_action_that_left_head_alone_is_no_activity()
    {
        WriteActions("actions:\n  fix:\n    prompt: x\n");
        Request("fix");

        Assert.False(await Loop().PollOnceAsync());
    }

    [Fact]
    public async Task An_invalid_actions_yml_is_logged_once_and_requests_are_still_deleted()
    {
        WriteActions("actions:\n  fix: [unclosed\n");
        Request("fix");
        _project.WriteCmd("0001-a");
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Equal(["run 0001-a"], _events);
        Assert.False(RequestExists("fix"));
        Assert.Contains("[action fix] request skipped: actions.yml is invalid", _log);
        Assert.Single(_log, l => l.StartsWith("actions.yml: ") && l.EndsWith("; actions skipped"));
    }

    [Fact]
    public async Task A_shutdown_starts_no_action()
    {
        WriteActions(Board);
        Request("fix");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Loop().PollOnceAsync(cts.Token);

        Assert.Empty(_events);
        Assert.True(RequestExists("fix"));
    }

    [Fact]
    public async Task A_request_ran_just_now_makes_the_same_scheduled_action_not_due()
    {
        WriteActions(Board);
        Request("board");

        await Loop().PollOnceAsync();

        Assert.Equal(["action board manual"], _events);
    }
}

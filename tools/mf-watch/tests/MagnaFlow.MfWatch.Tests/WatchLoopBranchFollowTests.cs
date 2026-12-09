using MagnaFlow.MfWatch.Config;
using MagnaFlow.MfWatch.Infrastructure;
using MagnaFlow.MfWatch.Watch;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>Branch follow (docs/specs/watch/mf-watch.md#branch-follow) against the fake git.</summary>
public class WatchLoopBranchFollowTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new() { Upstream = ("origin", "fase10"), RemoteBranches = ["main", "fase11"] };
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly List<string> _log = [];
    private readonly List<string> _events = [];

    public WatchLoopBranchFollowTests()
    {
        _git.Operations = _events;
        _processes.OnRunExecutable = (_, args) =>
        {
            _events.Add($"run {args[3]}");
            File.WriteAllText(_project.CmdPath(args[3]), TempProject.CmdMarkdown(status: "done"));
            return new ProcessResult(0, "", "", false);
        };
    }

    public void Dispose() => _project.Dispose();

    private WatchLoop Loop(bool followBranch = true) =>
        new(new WatchConfig { GitSync = true, FollowBranch = followBranch },
            _git, _processes, _project.Root, _log.Add, _notifier);

    private static Func<object> Fails() => () => new GitException("no such ref was fetched");

    private IEnumerable<(string Title, string Message)> WatchNotices =>
        _notifier.Notifications.Where(n => n.Title.StartsWith("mf-watch:"));

    [Fact]
    public async Task A_follow_dispatches_the_new_branchs_ready_command_in_the_same_poll()
    {
        _git.PullScript.Enqueue(Fails());
        _git.OnSwitch = _ => _project.WriteCmd("0001-a"); // the new branch's lane

        var activity = await Loop().PollOnceAsync();

        Assert.True(activity);
        Assert.Equal([
            "pull (failed)", "switch fase11", "pull (brought-commits=False)",
            "run 0001-a", "push", "pull (brought-commits=False)", "push"], _events);
        var notice = Assert.Single(WatchNotices);
        Assert.Equal(("mf-watch: branch switched", "branch fase10 is gone on origin; switched to fase11"), notice);
        Assert.Contains("branch fase10 is gone on origin; switched to fase11", _log);
    }

    [Fact]
    public async Task A_follow_without_a_command_still_counts_as_activity()
    {
        _git.PullScript.Enqueue(Fails());

        Assert.True(await Loop().PollOnceAsync());
    }

    [Theory]
    [InlineData("none", "no successor")]
    [InlineData("several", "several candidates: fase11, fase12")]
    [InlineData("dirty", "the working tree is dirty")]
    [InlineData("unpushed", "2 local commit(s) are not on origin")]
    [InlineData("switch", "git switch failed: fatal: nope")]
    [InlineData("fetch", "git fetch failed: fatal: offline")]
    public async Task A_gone_branch_that_is_not_followed_notifies_once_per_state(string scenario, string reason)
    {
        switch (scenario)
        {
            case "none": _git.RemoteBranches = ["main", "fase9", "fase11-fix"]; break;
            case "several": _git.RemoteBranches = ["fase12", "fase11"]; break;
            case "dirty": _git.Clean = false; break;
            case "unpushed": _git.Unpushed = 2; break;
            default: _git.SwitchError = reason; break;
        }
        _git.PullFails = true;
        _project.WriteCmd("0001-a");
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        var notice = Assert.Single(_notifier.Notifications);
        Assert.Equal(("mf-watch: branch gone", $"branch fase10 is gone on origin; not switched: {reason}"), notice);
        Assert.Empty(_processes.ExecutableCalls);
        Assert.DoesNotContain(_events, e => e.StartsWith("switch") || e.StartsWith("push"));
        Assert.Single(_log, l => l.StartsWith("git pull still failing, state unchanged since the last notice: branch fase10 is gone"));
    }

    [Fact]
    public async Task A_changed_reason_notifies_again()
    {
        _git.PullFails = true;
        _git.Clean = false;
        var loop = Loop();

        await loop.PollOnceAsync();
        _git.Clean = true;
        _git.Unpushed = 1;
        await loop.PollOnceAsync();

        Assert.Equal(2, _notifier.Notifications.Count);
        Assert.EndsWith("1 local commit(s) are not on origin", _notifier.Notifications[1].Message);
    }

    [Fact]
    public async Task A_successor_that_appears_on_a_later_poll_is_followed_although_the_failure_was_notified()
    {
        _git.RemoteBranches = ["main"];
        _git.PullScript.Enqueue(Fails());
        _git.PullScript.Enqueue(Fails());
        _git.PullScript.Enqueue(Fails());
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();
        _git.RemoteBranches = ["main", "fase11"];
        var activity = await loop.PollOnceAsync();

        Assert.True(activity);
        Assert.Equal(["mf-watch: branch gone", "mf-watch: branch switched"], _notifier.Notifications.Select(n => n.Title));
        Assert.Contains("switch fase11", _events);
    }

    [Fact]
    public async Task A_pull_that_fails_after_the_switch_is_an_ordinary_pull_failure()
    {
        _git.PullScript.Enqueue(Fails());
        _git.PullScript.Enqueue(() => new GitException("boom"));
        _project.WriteCmd("0001-a");

        await Loop().PollOnceAsync();

        Assert.Equal(["mf-watch: branch switched", "mf-watch: git pull failed"], _notifier.Notifications.Select(n => n.Title));
        Assert.Empty(_processes.ExecutableCalls);
    }

    [Fact]
    public async Task Follow_branch_off_gives_the_plain_pull_failure()
    {
        _git.PullFails = true;
        var loop = Loop(followBranch: false);

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Equal(("mf-watch: git pull failed", "pull rejected"), Assert.Single(_notifier.Notifications));
        Assert.Contains("git pull failed: pull rejected", _log);
        Assert.DoesNotContain(_events, e => e.StartsWith("switch"));
    }

    [Theory]
    [InlineData("ls-remote")]
    [InlineData("no upstream")]
    [InlineData("still there")]
    public async Task A_branch_that_is_not_proven_gone_gives_the_plain_pull_failure(string scenario)
    {
        switch (scenario)
        {
            case "ls-remote": _git.LsRemoteFails = true; break;
            case "no upstream": _git.Upstream = null; break;
            default: _git.RemoteBranches = ["fase10", "fase11"]; break;
        }
        _git.PullFails = true;
        var loop = Loop();

        await loop.PollOnceAsync();
        await loop.PollOnceAsync();

        Assert.Equal(("mf-watch: git pull failed", "pull rejected"), Assert.Single(_notifier.Notifications));
        Assert.Single(_log, l => l == "git pull still failing, state unchanged since the last notice: pull rejected");
        Assert.DoesNotContain(_events, e => e.StartsWith("switch"));
    }

    [Fact]
    public async Task A_conflict_is_never_a_follow()
    {
        _git.PullConflict = ["a.md"];

        await Loop().PollOnceAsync();

        Assert.Equal("mf-watch: git pull conflict", Assert.Single(_notifier.Notifications).Title);
        Assert.DoesNotContain(_events, e => e.StartsWith("switch"));
    }
}

using MagnaFlow.WorkerController.Config;
using MagnaFlow.WorkerController.Execution;
using MagnaFlow.WorkerController.Infrastructure;
using MagnaFlow.WorkerController.Prompts;

namespace MagnaFlow.WorkerController.Tests;

/// <summary>.magnaflow/&lt;id&gt;/state.yml through a run (docs/specs/concepts/evidence-layout.md#state-yml).</summary>
public class RunStateTests : IDisposable
{
    private const string Id = "0001-test";
    private const string ClaimMessage = "mf-worker: 0001-test -> running";

    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeAgentRunner _agent = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly List<string> _info = [];

    public void Dispose() => _project.Dispose();

    private string StatePath => RunState.FilePath(_project.EvidenceDirectory(Id));

    private TaskRunner CreateRunner(ProjectConfig? config = null) =>
        new(config ?? TestConfig.Create(), _git, _agent, _processes, _project.Root, _info.Add, _ => { });

    private ScannedCommand WriteAndScan(string content)
    {
        _project.WriteCmd(Id, content);
        return PromptScanner.FindById(PromptScanner.Scan(_project.Root), Id)!;
    }

    private RunStateInfo? State() => RunState.Read(_project.EvidenceDirectory(Id)).Info;

    [Fact]
    public async Task ItIsThereBeforeTheClaimCommit_NamesThisProcess_AndFollowsThePhases()
    {
        var seen = new List<string>();
        void Record(string at) => seen.Add($"{at}: {State()?.Phase} {State()?.Attempt}/{State()?.MaxAttempts}");
        RunStateInfo? atClaim = null;
        _git.CommitFailure = message =>
        {
            if (message == ClaimMessage) atClaim = State();
            Record(message == ClaimMessage ? "claim" : "terminal");
            return null;
        };
        _agent.OnRun = () => Record("agent");
        _processes.OnShell = Record;
        _git.CommitsAreOnARemoteTrackingRef = true; // no fold: the terminal commit is a commit of its own
        _git.StagedWorkChanges = false;
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(
            ["claim: plan 0/3", "agent: plan 0/3", "agent: agent 1/3", "build-cmd: build 1/3", "test-cmd: tests 1/3", "terminal: finishing 1/3"],
            seen);
        Assert.Equal(Environment.ProcessId, atClaim!.Pid);
        Assert.True(RunState.IsLive(atClaim, new SystemProcessProbe())); // the real process table of this OS
        Assert.False(File.Exists(StatePath)); // gone after `done`
        Assert.False(File.Exists(StatePath + ".tmp"));
    }

    [Fact]
    public async Task TheFileHasTheSixKeysOfTheSpec()
    {
        string? text = null;
        _agent.OnRun = () => text ??= File.ReadAllText(StatePath);
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Matches(
            @"^pid: \d+\nstarted: \d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}Z\nphase: plan\nattempt: 0\nmax_attempts: 3\nphase_since: \d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ\n$",
            text!);
    }

    [Fact]
    public async Task Aborted_DeletesIt()
    {
        _processes.ShellResults = new(Enumerable.Repeat(new ProcessResult(1, "boom", "", false), 3));
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public async Task QuestionsPause_DeletesIt()
    {
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));
        _agent.OnNextRun = () => _project.WritePln(Id, "# Plan\n\n## Open questions (this round)\n\n- Which one?\n");

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains(_git.Commits, c => c.Message == "mf-worker: 0001-test -> questions");
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public async Task StopRefusal_DeletesIt()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(1, "", "port in use", false));
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner(TestConfig.Create(hasRunServices: true)).RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public async Task FailedClaim_DeletesIt()
    {
        _git.CommitFailure = m => m == ClaimMessage ? new GitException("git commit failed (exit 128): index.lock exists") : null;
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await Assert.ThrowsAsync<GitException>(() => CreateRunner().RunAsync(scanned, new AgentSessionState()));

        Assert.False(File.Exists(StatePath));
        Assert.Equal(CmdStatus.Ready, CmdFile.Parse(scanned.Cmd!.FilePath, Id).Cmd!.Status);
    }

    [Fact]
    public async Task AGitFailureThatLeavesTheCommandRunning_KeepsIt()
    {
        // Exit 4 mid-run: the work commit on the work branch fails, the command stays `running`.
        _git.CommitFailure = m => m.StartsWith("command ") ? new GitException("git commit failed (exit 128): disk full") : null;
        var scanned = WriteAndScan(TempProject.CmdMarkdown());

        await Assert.ThrowsAsync<GitException>(() => CreateRunner().RunAsync(scanned, new AgentSessionState()));

        Assert.Equal(CmdStatus.Running, CmdFile.Parse(scanned.Cmd!.FilePath, Id).Cmd!.Status);
        Assert.Equal("finishing", State()!.Phase);
    }

    [Fact]
    public async Task ALostTerminalCommit_KeepsIt()
    {
        _git.CommitFailure = m => m == ClaimMessage ? null : new GitException("git commit failed (exit 128): disk full");
        _git.CommitsAreOnARemoteTrackingRef = true; // no fold: the terminal commit is a commit of its own
        _git.StagedWorkChanges = false;
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.EnvironmentError, exit);
        Assert.True(File.Exists(StatePath));
    }

    [Fact]
    public async Task AFailureToWriteIt_IsOneLineAndTheRunGoesOn()
    {
        // A folder where the file should be: every write and the delete fail.
        Directory.CreateDirectory(StatePath);
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains(_info, l => l.StartsWith("[0001-test] could not write state.yml (plan)"));
    }

    [Fact]
    public void Read_TellsNoFileFromAFileThatNamesNoProcess()
    {
        var dir = _project.EvidenceDirectory(Id);
        Assert.Equal((false, null), RunState.Read(dir));

        _project.WriteFile($".magnaflow/{Id}/state.yml", "phase: plan\n");
        Assert.Equal((true, null), RunState.Read(dir));

        _project.WriteFile($".magnaflow/{Id}/state.yml",
            "pid: 48213\nstarted: 2026-12-09T12:46:10.4821730Z   # the worker's process start time\nphase: agent\nattempt: 1\nmax_attempts: 3\nphase_since: 2026-12-09T12:51:02Z\n");
        var info = RunState.Read(dir).Info!;
        Assert.Equal(48213, info.Pid);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 46, 10, TimeSpan.Zero).AddTicks(4821730), info.Started);
        Assert.Equal(("agent", 1, 3), (info.Phase, info.Attempt, info.MaxAttempts));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1.9, true)]
    [InlineData(-1.9, true)]
    [InlineData(2.5, false)] // the PID exists, but it is another process now
    [InlineData(-3600, false)]
    public void IsLive_NeedsThePidAndItsStartTimeWithinTwoSeconds(double offsetSeconds, bool live)
    {
        var started = new DateTimeOffset(2026, 12, 9, 12, 46, 10, TimeSpan.Zero);
        var info = new RunStateInfo(4242, started, "plan", 0, 3);
        var probe = new FakeProcessProbe { Processes = { [4242] = started.AddSeconds(offsetSeconds) } };

        Assert.Equal(live, RunState.IsLive(info, probe));
        Assert.False(RunState.IsLive(info with { Pid = 4243 }, probe)); // no such process
    }
}

using MagnaFlow.WorkerController.Config;
using MagnaFlow.WorkerController.Execution;
using MagnaFlow.WorkerController.Infrastructure;
using MagnaFlow.WorkerController.Prompts;

namespace MagnaFlow.WorkerController.Tests;

/// <summary>`mf-worker recover` (docs/specs/worker/recover.md), against fakes.</summary>
public class RecoverTests : IDisposable
{
    private const string Id = "0001-test";
    private const int DeadPid = 4242;
    private static readonly DateTimeOffset Started = new(2026, 12, 9, 12, 46, 10, TimeSpan.Zero);

    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeAgentRunner _agent = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeProcessProbe _probe = new();
    private readonly List<string> _out = [];
    private readonly List<string> _errors = [];

    public void Dispose() => _project.Dispose();

    private string StatePath => RunState.FilePath(_project.EvidenceDirectory(Id));
    private string CmdPath => Path.Combine(_project.Root, "docs", "prompts", "0001-cmd-test.md");
    private string RstPath => Path.Combine(_project.Root, "docs", "prompts", "0001-rst-test.md");
    private CmdFile Cmd => CmdFile.Parse(CmdPath, Id).Cmd!;

    private TaskRunner CreateRunner(ProjectConfig? config = null) =>
        new(config ?? TestConfig.Create(), _git, _agent, _processes, _project.Root, _out.Add, _errors.Add,
            isWindows: false, processProbe: _probe);

    private void WriteState(int pid = DeadPid) =>
        _project.WriteFile($".magnaflow/{Id}/state.yml",
            $"pid: {pid}\nstarted: {Started.UtcDateTime:o}\nphase: plan\nattempt: 0\nmax_attempts: 3\nphase_since: 2026-12-09T12:46:11Z\n");

    private void Interrupted(int attempts = 0, int? maxAttempts = 3, string status = "running")
    {
        _project.WriteCmd(Id, TempProject.CmdMarkdown(status: status, branch: null, attempts: attempts, maxAttempts: maxAttempts));
        WriteState();
    }

    private async Task AssertRefusedAsync(string reason)
    {
        var cmdBefore = File.ReadAllText(CmdPath);
        var stateBefore = File.Exists(StatePath) ? File.ReadAllText(StatePath) : null;

        var exit = await CreateRunner().RecoverAsync(Id);

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Equal([$"refused: {reason}"], _out);
        Assert.Equal(cmdBefore, File.ReadAllText(CmdPath));
        Assert.Equal(stateBefore, File.Exists(StatePath) ? File.ReadAllText(StatePath) : null);
        Assert.Empty(_git.MutatingOperations);
        Assert.Empty(_processes.ExecutableCalls);
    }

    // --- Refusals, in order ---

    [Theory]
    [InlineData("done")]
    [InlineData("ready")]
    [InlineData("questions")]
    public async Task NotRunning_IsRefused(string status)
    {
        Interrupted(status: status);

        await AssertRefusedAsync($"0001-test is {status}, not running");
    }

    [Fact]
    public async Task RunningWithoutStateYml_IsRefused_ItIsNotThisMachinesToJudge()
    {
        _project.WriteCmd(Id, TempProject.CmdMarkdown(status: "running", branch: null));

        await AssertRefusedAsync("0001-test was not claimed by a worker on this machine");
    }

    [Fact]
    public async Task AStateYmlThatNamesNoProcess_IsRefused()
    {
        _project.WriteCmd(Id, TempProject.CmdMarkdown(status: "running", branch: null));
        _project.WriteFile($".magnaflow/{Id}/state.yml", "phase: plan\n");

        await AssertRefusedAsync("0001-test has an unreadable state.yml");
    }

    [Fact]
    public async Task ALiveWorker_IsRefused_NamingItsPid()
    {
        Interrupted();
        _probe.Processes[DeadPid] = Started.AddSeconds(1);
        _git.DirtyPaths = ["src/a.cs"]; // the live worker is checked before the tree

        await AssertRefusedAsync("0001-test is still running (pid 4242)");
    }

    [Fact]
    public async Task ADirtyTree_IsRefused_AndLeftAsItIs()
    {
        Interrupted();
        _git.DirtyPaths = ["src/a.cs", "src/b.cs", "docs/x.md", "new.txt"];

        await AssertRefusedAsync("the working tree has changes (4 paths)");
    }

    [Fact]
    public async Task OnAWorkBranch_IsRefused()
    {
        Interrupted();
        _project.WriteCmd("0002-other", TempProject.CmdMarkdown(branch: "task/0002-other"));
        _git.CurrentBranch = "task/0002-other";

        await AssertRefusedAsync("the working copy is on 'task/0002-other', the work branch of 0002-other");
    }

    // --- Set back ---

    [Fact]
    public async Task APidThatExistsWithAnotherStartTime_IsNotLive_SoTheRunIsSetBack()
    {
        Interrupted();
        _probe.Processes[DeadPid] = Started.AddHours(3); // the PID was handed out again

        var exit = await CreateRunner().RecoverAsync(Id);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(CmdStatus.Ready, Cmd.Status);
    }

    [Fact]
    public async Task BelowMaxAttempts_SetsReady_CostsAnAttempt_CommitsOnlyTheCmdFile_AndDeletesStateYml()
    {
        Interrupted(attempts: 0);
        _git.Remote = "origin";

        var exit = await CreateRunner().RecoverAsync(Id);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal((CmdStatus.Ready, 1), (Cmd.Status, Cmd.Attempts));
        var commit = Assert.Single(_git.Commits);
        Assert.Equal("mf-worker: 0001-test -> ready (interrupted, attempt 1/3 used)", commit.Message);
        Assert.Equal(["docs/prompts/0001-cmd-test.md"], commit.Paths);
        Assert.Contains("push origin main", _git.Operations);
        Assert.False(File.Exists(StatePath));
        Assert.False(File.Exists(RstPath));
        Assert.Equal("[0001-test] interrupted run set back to ready (attempt 1/3 used)", _out[^1]); // the last line: mf-watch's message
        Assert.Empty(_processes.ExecutableCalls); // nothing else runs: no mf-run, no hook
        Assert.Empty(_agent.Prompts);
    }

    [Fact]
    public async Task AFailedPush_IsAWarning_NotAFailure()
    {
        Interrupted();
        _git.Remote = "origin";
        _git.PushFails = true;

        var exit = await CreateRunner().RecoverAsync(Id);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains(_out, l => l.Contains("commits remain local"));
    }

    [Fact]
    public async Task AFailedCommit_LeavesTheCommandRunningAndStateYmlInPlace()
    {
        Interrupted();
        var before = File.ReadAllBytes(CmdPath);
        _git.CommitFailure = _ => new GitException("git commit failed (exit 128): index.lock exists");

        await Assert.ThrowsAsync<GitException>(() => CreateRunner().RecoverAsync(Id));

        Assert.Equal(before, File.ReadAllBytes(CmdPath));
        Assert.True(File.Exists(StatePath));
    }

    // --- The bound ---

    [Fact]
    public async Task AtMaxAttempts_EndsAborted_WithAFallbackRst_MfRunStart_AndTheAfterRunHook()
    {
        const string hook = "scripts/hooks/after-run";
        var hookPath = Path.GetFullPath(_project.WriteFile(hook + ".sh", "#!/bin/sh\n"));
        Interrupted(attempts: 2);
        _git.Remote = "origin";
        List<string>? gitAtHook = null;
        _processes.OnExecutable = args => { if (args.Count == 2 && args[1] == "aborted") gitAtHook = [.. _git.Operations]; };

        var exit = await CreateRunner(TestConfig.Create(hasRunServices: true, hasRunStable: true, afterRunHook: hook)).RecoverAsync(Id);

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal((CmdStatus.Aborted, 3), (Cmd.Status, Cmd.Attempts));
        var commit = Assert.Single(_git.Commits);
        Assert.Equal("mf-worker: 0001-test -> aborted (interrupted, 3 attempt(s))", commit.Message);
        Assert.Contains("docs/prompts/0001-cmd-test.md", commit.Paths);
        Assert.Contains("docs/prompts/0001-rst-test.md", commit.Paths);
        var rst = File.ReadAllText(RstPath);
        Assert.Contains("summary: \"Aborted: the run was interrupted 3 time(s) and was not started again", rst);
        Assert.Contains("## Abort reason", rst);
        Assert.Contains("interrupted 3 time(s)", rst);
        // mf-run start before the commit, the hook after its push; no promote, no stop.
        Assert.Equal(
            [("mf-run", "start"), (hookPath, Id)],
            _processes.ExecutableCalls.Select(c => (c.Executable, c.Arguments[0])));
        Assert.Equal(["0001-test", "aborted"], _processes.ExecutableCalls[1].Arguments);
        Assert.StartsWith("push origin", gitAtHook![^1]);
        Assert.Contains("[0001-test] interrupted 3 times: aborted", _out);
        Assert.False(File.Exists(StatePath));
    }

    [Fact]
    public async Task RecoverNeverLeavesAReadyCommandWithItsAttemptsUsedUp_SoTheReRunResetCannotUndoTheBound()
    {
        // A run that starts from `ready` with attempts >= max_attempts resets them to 0. If recover
        // left such a command `ready`, a command that kills its worker every time would never stop.
        Interrupted(attempts: 0, maxAttempts: 2);

        Assert.Equal(ExitCodes.Success, await CreateRunner().RecoverAsync(Id));
        Assert.Equal((CmdStatus.Ready, 1), (Cmd.Status, Cmd.Attempts)); // 1 < 2: the next run keeps counting

        // The next run claims it and is killed again.
        File.WriteAllText(CmdPath, File.ReadAllText(CmdPath).Replace("status: ready", "status: running"));
        WriteState();

        Assert.Equal(ExitCodes.TaskFailed, await CreateRunner().RecoverAsync(Id));
        Assert.Equal((CmdStatus.Aborted, 2), (Cmd.Status, Cmd.Attempts));
    }

    [Fact]
    public async Task MaxAttemptsFallsBackToTheConfigDefault()
    {
        Interrupted(attempts: 0, maxAttempts: null);

        var exit = await CreateRunner(TestConfig.Create(maxAttempts: 1)).RecoverAsync(Id);

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal("mf-worker: 0001-test -> aborted (interrupted, 1 attempt(s))", _git.Commits.Single().Message);
    }

    [Fact]
    public async Task ALostTerminalCommit_ExitsFourAndKeepsStateYml()
    {
        Interrupted(attempts: 2);
        _git.CommitFailure = _ => new GitException("git commit failed (exit 128): disk full");

        var exit = await CreateRunner().RecoverAsync(Id);

        Assert.Equal(ExitCodes.EnvironmentError, exit);
        Assert.True(File.Exists(StatePath));
    }

    // --- Before the checks ---

    [Fact]
    public async Task UnknownId_IsAUsageError()
    {
        var exit = await CreateRunner().RecoverAsync("0009-nope");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains(_errors, e => e.Contains("unknown command '0009-nope'"));
    }

    [Fact]
    public async Task AHookScriptThatDoesNotResolve_IsAConfigError_BeforeAnythingIsWritten()
    {
        Interrupted();

        var exit = await CreateRunner(TestConfig.Create(afterRunHook: "scripts/missing")).RecoverAsync(Id);

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Equal(CmdStatus.Running, Cmd.Status);
        Assert.True(File.Exists(StatePath));
    }

    [Fact]
    public async Task RunOnARunningCommand_IsStillRefused_AlsoWithAStateYml()
    {
        Interrupted();
        var scanned = PromptScanner.FindById(PromptScanner.Scan(_project.Root), Id)!;

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Empty(_git.MutatingOperations);
    }
}

/// <summary>`recover` against the real git CLI: what its commit holds, and what counts as a clean tree.</summary>
public class RecoverRealGitTests : IDisposable
{
    private const string Id = "0001-test";

    private readonly TempProject _project = new();
    private readonly List<string> _out = [];

    public void Dispose() => _project.Dispose();

    private string Git(params string[] args)
    {
        var result = new CliWrapProcessRunner()
            .RunExecutableAsync("git", args, _project.Root, timeout: TimeSpan.FromSeconds(30))
            .GetAwaiter().GetResult();
        Assert.True(result.Succeeded, $"git {string.Join(' ', args)}: {result.StdErr}");
        return result.StdOut.Trim();
    }

    private string StatePath => RunState.FilePath(_project.EvidenceDirectory(Id));

    /// <summary>A repo whose command was claimed (`running` is committed) by a worker that is gone.</summary>
    private TaskRunner Seed(bool ignoreMagnaflow)
    {
        Git("init", "--quiet", "--initial-branch=main");
        Git("config", "user.email", "test@example.com");
        Git("config", "user.name", "mf-tests");
        if (ignoreMagnaflow)
            _project.WriteFile(".gitignore", ".magnaflow/*\n!.magnaflow/config.yml\n");
        _project.WriteFile("src/a.txt", "a\n");
        _project.WriteCmd(Id, TempProject.CmdMarkdown(status: "running", branch: null));
        Git("add", "-A");
        Git("commit", "--quiet", "-m", "mf-worker: 0001-test -> running");
        _project.WriteFile($".magnaflow/{Id}/state.yml",
            "pid: 4242\nstarted: 2026-12-09T12:46:10.0000000Z\nphase: plan\nattempt: 0\nmax_attempts: 3\nphase_since: 2026-12-09T12:46:11Z\n");

        var processes = new CliWrapProcessRunner();
        return new TaskRunner(TestConfig.Create(), new GitClient(processes, _project.Root), new FakeAgentRunner(),
            processes, _project.Root, _out.Add, _ => { }, processProbe: new FakeProcessProbe());
    }

    [Fact]
    public async Task SetBack_IsOneCommitOfTheCmdFileAlone_OnACleanTree()
    {
        var runner = Seed(ignoreMagnaflow: true);

        var exit = await runner.RecoverAsync(Id);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("mf-worker: 0001-test -> ready (interrupted, attempt 1/3 used)", Git("log", "-1", "--format=%s"));
        Assert.Equal("docs/prompts/0001-cmd-test.md", Git("show", "--name-only", "--format=", "HEAD"));
        Assert.Equal("", Git("status", "--porcelain")); // so the file on disk is the committed one
        var cmd = File.ReadAllText(Path.Combine(_project.Root, "docs", "prompts", "0001-cmd-test.md"));
        Assert.Contains("status: ready", cmd);
        Assert.Contains("attempts: 1", cmd);
        Assert.False(File.Exists(StatePath));
    }

    [Theory]
    [InlineData("src/a.txt", "changed\n", "1 path")] // a tracked file the agent edited
    [InlineData("src/new.txt", "new\n", "1 path")]   // an untracked file it left behind
    public async Task ChangesInTheTree_AreRefused_AndNothingIsTouched(string path, string content, string count)
    {
        var runner = Seed(ignoreMagnaflow: true);
        _project.WriteFile(path, content);
        var head = Git("rev-parse", "HEAD");
        var status = Git("status", "--porcelain");

        var exit = await runner.RecoverAsync(Id);

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Equal([$"refused: the working tree has changes ({count})"], _out);
        Assert.Equal(head, Git("rev-parse", "HEAD"));
        Assert.Equal(status, Git("status", "--porcelain"));
        Assert.Equal(content, File.ReadAllText(Path.Combine(_project.Root, path)));
        Assert.True(File.Exists(StatePath));
    }

    [Fact]
    public async Task InAProjectThatTracksMagnaflow_StateYmlIsNeitherAChangeNorCommitted()
    {
        // No .gitignore: .magnaflow/ is tracked. The leftover state.yml alone must not count as a
        // change in the tree, or nothing could ever be set back there.
        var runner = Seed(ignoreMagnaflow: false);
        var git = new GitClient(new CliWrapProcessRunner(), _project.Root);
        Assert.True(await git.IsWorkingTreeCleanAsync());
        Assert.Empty(await git.GetDirtyPathsAsync());

        // Staging the evidence folder (an outcome commit) leaves it out, next to a log that goes in.
        _project.WriteFile($".magnaflow/{Id}/claude.log", "line\n");
        await git.StageIfPresentAsync($".magnaflow/{Id}");
        Assert.Equal($".magnaflow/{Id}/claude.log", Git("diff", "--cached", "--name-only"));
        Git("commit", "--quiet", "-m", "evidence");

        var exit = await runner.RecoverAsync(Id);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("docs/prompts/0001-cmd-test.md", Git("show", "--name-only", "--format=", "HEAD"));
        Assert.DoesNotContain("state.yml", Git("ls-files"));
    }
}

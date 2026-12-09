using MagnaFlow.WorkerController.Config;
using MagnaFlow.WorkerController.Execution;
using MagnaFlow.WorkerController.Infrastructure;
using MagnaFlow.WorkerController.Prompts;

namespace MagnaFlow.WorkerController.Tests;

/// <summary>hooks.after_run (docs/specs/concepts/worker-run.md#after-run-hook).</summary>
public class AfterRunHookTests : IDisposable
{
    private const string Hook = "scripts/hooks/after-run";

    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeAgentRunner _agent = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly List<string> _info = [];
    private readonly string _hookPath;

    // Full path: the separators the resolver gives on Windows.
    public AfterRunHookTests() => _hookPath = Path.GetFullPath(_project.WriteFile(Hook + ".sh", "#!/bin/sh\n"));

    public void Dispose() => _project.Dispose();

    private TaskRunner CreateRunner(ProjectConfig? config = null) =>
        new(config ?? TestConfig.Create(afterRunHook: Hook), _git, _agent, _processes, _project.Root, _info.Add, _ => { }, isWindows: false);

    private ScannedCommand WriteAndScan(string content, string id = "0001-test")
    {
        _project.WriteCmd(id, content);
        return PromptScanner.FindById(PromptScanner.Scan(_project.Root), id)!;
    }

    private IEnumerable<(string Executable, IReadOnlyList<string> Arguments)> HookCalls =>
        _processes.ExecutableCalls.Where(c => c.Executable == _hookPath);

    private static CmdFile Reparse(ScannedCommand scanned) => CmdFile.Parse(scanned.Cmd!.FilePath, scanned.Id).Cmd!;

    [Fact]
    public async Task Done_RunsTheHookWithIdAndStatusAfterTheTerminalCommitAndPush()
    {
        _git.Remote = "origin";
        List<string>? gitAtHook = null;
        _processes.OnExecutable = args => { if (args.Count == 2 && args[1] == "done") gitAtHook = [.. _git.Operations]; };
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        var call = Assert.Single(HookCalls);
        Assert.Equal(["0001-test", "done"], call.Arguments);
        Assert.Equal(TimeSpan.FromMinutes(5), _processes.ExecutableTimeouts.Single());
        Assert.StartsWith("push origin", gitAtHook![^1]);
        Assert.Single(_git.Commits); // a clean hook adds no commit
        Assert.Single(_git.Operations, o => o.StartsWith("push"));
        Assert.DoesNotContain("## Warning", File.ReadAllText(Reparse(scanned).RstPath));
        var log = File.ReadAllText(Path.Combine(_project.EvidenceDirectory("0001-test"), "hook.log"));
        Assert.Contains("=== after_run done — ", log);
    }

    [Fact]
    public async Task Aborted_RunsTheHookWithAborted()
    {
        for (var i = 0; i < 3; i++)
            _processes.ShellResults.Enqueue(new ProcessResult(1, "boom", "", false));
        var scanned = WriteAndScan(TempProject.CmdMarkdown());

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal(["0001-test", "aborted"], Assert.Single(HookCalls).Arguments);
    }

    [Fact]
    public async Task Questions_RunsTheHookAfterThePauseCommit()
    {
        List<string>? gitAtHook = null;
        _processes.OnExecutable = _ => gitAtHook = [.. _git.Operations];
        var scanned = WriteAndScan(TempProject.CmdMarkdown());
        PlnFile.Write(scanned.Cmd!.PlnPath, "Plan.", openQuestions: ["Which one?"]);

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(["0001-test", "questions"], Assert.Single(HookCalls).Arguments);
        Assert.Equal("commit mf-worker: 0001-test -> questions", gitAtHook![^1]);
    }

    [Fact]
    public async Task FailingHookAtQuestions_WritesNoRstAndKeepsThePause()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(3, "", "", false));
        var scanned = WriteAndScan(TempProject.CmdMarkdown());
        PlnFile.Write(scanned.Cmd!.PlnPath, "Plan.", openQuestions: ["Which one?"]);

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        var cmd = Reparse(scanned);
        Assert.Equal(CmdStatus.Questions, cmd.Status);
        Assert.False(RstFile.Exists(cmd.RstPath));
        Assert.Contains(_info, l => l.Contains("warning: hooks.after_run") && l.Contains("exited with code 3"));
        Assert.Equal("mf-worker: 0001-test -> questions", _git.Commits[^1].Message);
    }

    [Fact]
    public async Task HookRunsBeforePromote()
    {
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await CreateRunner(TestConfig.Create(afterRunHook: Hook, hasRunServices: true, hasRunStable: true))
            .RunAsync(scanned, new AgentSessionState());

        Assert.Equal(["stop", "start", "0001-test", "promote"], _processes.ExecutableCalls.Select(c => c.Arguments[0]));
    }

    [Fact]
    public async Task FailingHook_IsAWarningInTheRstInAFollowUpCommit()
    {
        _git.Remote = "origin";
        _processes.ExecutableResults.Enqueue(new ProcessResult(7, "board unreachable", "", false));
        _processes.EchoExecutableStdOut = true;
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        var cmd = Reparse(scanned);
        Assert.Equal(CmdStatus.Done, cmd.Status);
        var rst = File.ReadAllText(cmd.RstPath);
        Assert.Contains("## Warning", rst);
        Assert.Contains("hooks.after_run (scripts/hooks/after-run) exited with code 7", rst);
        Assert.Single(HookCalls); // never a retry
        var (message, paths) = _git.Commits[^1];
        Assert.Equal("mf-worker: 0001-test -> after_run hook warning", message);
        Assert.Equal(["docs/prompts/0001-rst-test.md"], paths);
        Assert.StartsWith("push origin", _git.Operations[^1]); // the warning is pushed too
        Assert.Contains("board unreachable", File.ReadAllText(Path.Combine(_project.EvidenceDirectory("0001-test"), "hook.log")));
    }

    [Fact]
    public async Task HookTimeout_IsAWarningAndLeavesTheStatusAlone()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(-1, "", "", TimedOut: true));
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        var cmd = Reparse(scanned);
        Assert.Equal(CmdStatus.Done, cmd.Status);
        Assert.Contains("timed out after 5 minute(s)", File.ReadAllText(cmd.RstPath));
    }

    [Fact]
    public async Task HookThatLeavesTheTreeDirty_IsAWarningAndLeavesTheStatusAlone()
    {
        _processes.OnExecutable = _ => _git.DirtyPaths.Add("board-cache.json");
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        var cmd = Reparse(scanned);
        Assert.Equal(CmdStatus.Done, cmd.Status);
        var rst = File.ReadAllText(cmd.RstPath);
        Assert.Contains("left the working tree dirty (board-cache.json)", rst);
        Assert.Equal(["docs/prompts/0001-rst-test.md"], _git.Commits[^1].Paths); // the hook's leftovers stay out
    }

    [Fact]
    public async Task HookThatCannotStart_IsAWarningToo()
    {
        _processes.NextExecutableThrows = new InvalidOperationException("permission denied");
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        var exit = await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("could not be started: permission denied", File.ReadAllText(Reparse(scanned).RstPath));
    }

    [Fact]
    public async Task HookThatCommits_GetsItsCommitPushed()
    {
        _git.Remote = "origin";
        _processes.OnExecutable = _ => _git.CommitBehindTheWorkersBack();
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await CreateRunner().RunAsync(scanned, new AgentSessionState());

        Assert.Equal(2, _git.Operations.Count(o => o.StartsWith("push origin main")));
        Assert.Single(_git.Commits); // the worker itself adds none
    }

    [Fact]
    public async Task TrackedEvidence_HookLogIsCommittedWithoutAWarning()
    {
        _processes.OnExecutable = _ => _git.DirtyPaths.Add(".magnaflow/0001-test/hook.log");
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await CreateRunner().RunAsync(scanned, new AgentSessionState());

        var (message, paths) = _git.Commits[^1];
        Assert.Equal("mf-worker: 0001-test -> after_run hook log", message);
        Assert.Equal([".magnaflow/0001-test"], paths);
        Assert.DoesNotContain("## Warning", File.ReadAllText(Reparse(scanned).RstPath));
    }

    [Fact]
    public async Task MissingScript_IsUsageErrorBeforeTheClaim()
    {
        var scanned = WriteAndScan(TempProject.CmdMarkdown());
        var before = File.ReadAllText(scanned.Cmd!.FilePath);

        var exit = await CreateRunner(TestConfig.Create(afterRunHook: "scripts/hooks/typo")).RunAsync(scanned, new AgentSessionState());

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Equal(before, File.ReadAllText(scanned.Cmd.FilePath));
        Assert.Empty(_git.MutatingOperations);
        Assert.Empty(_agent.Prompts);
        Assert.Contains(_info, l => l.Contains("hooks.after_run script not found"));
    }

    [Fact]
    public async Task NoHook_NoProcessNoCommitNoLog()
    {
        var scanned = WriteAndScan(TempProject.CmdMarkdown(branch: null));

        await CreateRunner(TestConfig.Create()).RunAsync(scanned, new AgentSessionState());

        Assert.Empty(_processes.ExecutableCalls);
        Assert.Single(_git.Commits);
        Assert.False(File.Exists(Path.Combine(_project.EvidenceDirectory("0001-test"), "hook.log")));
    }

    [Fact]
    public async Task StopRefusal_DoesNotRunTheHook()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(1, "", "", false)); // stop fails
        var scanned = WriteAndScan(TempProject.CmdMarkdown());

        await CreateRunner(TestConfig.Create(afterRunHook: Hook, hasRunServices: true)).RunAsync(scanned, new AgentSessionState());

        Assert.Empty(HookCalls);
    }
}

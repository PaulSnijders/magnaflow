using MagnaFlow.WorkerController.Actions;
using MagnaFlow.WorkerController.Agents;
using MagnaFlow.WorkerController.Infrastructure;

namespace MagnaFlow.WorkerController.Tests;

public class ActionRunnerTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly FakeGitClient _git = new();
    private readonly FakeProcessRunner _processes = new();
    private readonly FakeAgentRunner _agent = new();
    private readonly List<string> _output = [];
    private readonly List<string> _errors = [];
    private DateTimeOffset _now = new(2026, 10, 13, 9, 0, 0, TimeSpan.FromHours(2));

    public ActionRunnerTests()
    {
        _project.WriteFile(".magnaflow/actions.yml", """
            actions:
              hello:
                script: tools/hello
                args: ["a", "b"]
                timeout_minutes: 7
              ask:
                prompt: Resolve the conflict.
            """);
        _project.WriteFile("tools/hello", "#!/bin/sh\necho hi\n");
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\ntest:\n  command: t\n");
    }

    public void Dispose() => _project.Dispose();

    private ActionRunner Runner() =>
        new(_git, _processes, _ => _agent, _project.Root, _output.Add, _errors.Add, () => _now, isWindows: false);

    private string LogPath(string name) => ActionLog.PathFor(_project.Root, name);

    [Fact]
    public async Task Unknown_name_is_a_usage_error()
    {
        var exit = await Runner().RunAsync("nope", "manual");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("unknown action 'nope'", _errors.Single());
        Assert.Empty(_processes.ExecutableCalls);
    }

    private void WriteGoodAndBad() => _project.WriteFile(".magnaflow/actions.yml", """
        actions:
          hello:
            script: tools/hello
          bad:
            script: tools/hello
            cron: "0 4 * * 9"
        """);

    [Fact]
    public async Task A_valid_action_runs_while_another_has_an_invalid_cron()
    {
        WriteGoodAndBad();

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Empty(_errors);
        Assert.Single(_processes.ExecutableCalls);
    }

    [Fact]
    public async Task An_invalid_action_is_a_usage_error_with_its_problems()
    {
        WriteGoodAndBad();

        var exit = await Runner().RunAsync("bad", "manual");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Equal($"{ActionsFile.PathFor(_project.Root)}: action 'bad': cron '0 4 * * 9': day-of-week 9 is out of range 0-7", _errors.Single());
        Assert.Empty(_processes.ExecutableCalls);
    }

    [Fact]
    public async Task A_missing_script_is_a_usage_error()
    {
        File.Delete(Path.Combine(_project.Root, "tools", "hello"));

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("script not found", _errors.Single());
    }

    [Fact]
    public async Task A_running_command_refuses_without_running_or_logging()
    {
        _project.WriteCmd("0001-busy", TempProject.CmdMarkdown(status: "running"));

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Equal(["refused: a command is running (0001-busy)"], _output);
        Assert.Empty(_processes.ExecutableCalls);
        Assert.False(File.Exists(LogPath("hello")));
        var last = ActionLastRun.Load(_project.Root, "hello");
        Assert.Equal("a command is running (0001-busy)", last.Refused);
        Assert.Equal(_now, last.RefusedAt);
        Assert.Null(last.RunAt);
    }

    [Fact]
    public async Task A_dirty_tree_refuses_and_keeps_the_last_run()
    {
        new ActionLastRun(_now.AddHours(-1), "manual", "ok", 3, null, null, null, null).Save(_project.Root, "hello");
        _git.Clean = false;

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Empty(_processes.ExecutableCalls);
        Assert.False(File.Exists(LogPath("hello")));
        var last = ActionLastRun.Load(_project.Root, "hello");
        Assert.Equal("the working tree is dirty", last.Refused);
        Assert.Equal("ok", last.Result);
        Assert.Equal(_now.AddHours(-1), last.RunAt);
    }

    [Fact]
    public async Task A_script_that_succeeds_is_logged_and_recorded()
    {
        new ActionLastRun(null, null, null, null, _now.AddHours(-1), "the working tree is dirty", _now.AddHours(-2), "condition").Save(_project.Root, "hello");
        _processes.OnExecutable = _ => _now = _now.AddSeconds(4);

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.Success, exit);
        var call = _processes.ExecutableCalls.Single();
        Assert.Equal(Path.Combine(_project.Root, "tools", "hello"), call.Executable);
        Assert.Equal(["a", "b"], call.Arguments);
        var log = File.ReadAllText(LogPath("hello"));
        Assert.StartsWith("=== action hello (schedule) — 2026-10-13T09:00:00 ===", log);
        Assert.Contains("=== result: ok — 4s ===", log);
        Assert.NotEqual(0xEF, File.ReadAllBytes(LogPath("hello"))[0]); // no BOM
        var last = ActionLastRun.Load(_project.Root, "hello");
        Assert.Equal(("schedule", "ok", 4), (last.Trigger, last.Result, last.DurationSeconds));
        Assert.Null(last.Refused); // a run newer than the refusal clears it
        Assert.Null(last.SkippedAt); // and the skip
        Assert.Equal("action hello (schedule): started", _output[0]);
    }

    [Fact]
    public async Task The_log_is_appended_run_after_run()
    {
        await Runner().RunAsync("hello", "manual");
        await Runner().RunAsync("hello", "manual");

        var headers = File.ReadAllLines(LogPath("hello")).Count(l => l.StartsWith("=== action hello"));
        Assert.Equal(2, headers);
    }

    [Fact]
    public async Task A_failing_script_is_failed_with_its_exit_code()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(5, "", "", false));

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Contains("=== result: failed (exit 5)", File.ReadAllText(LogPath("hello")));
        Assert.Equal("failed (exit 5)", ActionLastRun.Load(_project.Root, "hello").Result);
    }

    [Fact]
    public async Task A_script_that_times_out_is_timeout()
    {
        _processes.ExecutableResults.Enqueue(new ProcessResult(-1, "", "", TimedOut: true));

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal("timeout", ActionLastRun.Load(_project.Root, "hello").Result);
    }

    [Fact]
    public async Task A_tree_left_dirty_is_failed()
    {
        _processes.OnExecutable = _ => _git.Clean = false;

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Contains("=== result: failed (left the tree dirty)", File.ReadAllText(LogPath("hello")));
    }

    [Fact]
    public async Task A_prompt_is_sent_as_is_without_a_resume_and_logs_its_final_text()
    {
        _agent.Results.Enqueue(new AgentResult(0, "s-1", "All conflicts resolved.", TimedOut: false));

        var exit = await Runner().RunAsync("ask", "manual");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(["Resolve the conflict."], _agent.Prompts);
        Assert.Equal([null], _agent.ResumeIds);
        var lines = File.ReadAllLines(LogPath("ask"));
        Assert.Contains("{\"fake\":\"line 1\"}", lines);
        Assert.Equal("All conflicts resolved.", lines[^2]);
        Assert.StartsWith("=== result: ok", lines[^1]);
    }

    [Fact]
    public async Task A_prompt_action_runs_its_agent_under_the_actions_timeout()
    {
        _project.WriteFile(".magnaflow/actions.yml", """
            actions:
              ask:
                prompt: Resolve the conflict.
                timeout_minutes: 9
            """);
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\ndefaults:\n  command_timeout_minutes: 20\n  agent_timeout_minutes: 60\n");
        Config.ProjectConfig? seen = null;
        var runner = new ActionRunner(_git, _processes, c => { seen = c; return _agent; }, _project.Root, _output.Add, _errors.Add, () => _now, isWindows: false);

        await runner.RunAsync("ask", "manual");

        Assert.Equal(TimeSpan.FromMinutes(9), seen!.AgentTimeout);
        Assert.Equal(TimeSpan.FromMinutes(20), seen.CommandTimeout);
    }

    private const string ProfileConfig = """
        build:
          command: b
        agent:
          args: ["--permission-mode", "bypassPermissions"]
          profiles:
            gate:
              access: read
              commands: ["magnaboard"]
              timeout_minutes: 4
        """;

    private async Task<(int Exit, Config.ProjectConfig? Seen)> RunAskAsync(string actionYaml, string config = ProfileConfig)
    {
        _project.WriteFile(".magnaflow/actions.yml", "actions:\n  ask:\n    prompt: Judge the item.\n" + actionYaml);
        _project.WriteFile(".magnaflow/config.yml", config);
        Config.ProjectConfig? seen = null;
        var runner = new ActionRunner(_git, _processes, c => { seen = c; return _agent; }, _project.Root, _output.Add, _errors.Add, () => _now, isWindows: false);
        return (await runner.RunAsync("ask", "manual"), seen);
    }

    [Fact]
    public async Task A_prompt_action_with_a_profile_runs_under_its_argv_and_timeout()
    {
        var (exit, seen) = await RunAskAsync("    profile: gate\n");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(
            ["--restricted", "--permission-mode", "dontAsk", "--tools", "Read,Grep,Glob,Bash",
             "--allowedTools", "Bash(magnaboard *)", "--strict-mcp-config", "--permission-prompts", "none"],
            seen!.AgentArgs);
        Assert.Equal(TimeSpan.FromMinutes(4), seen.AgentTimeout);
        Assert.Equal(["Judge the item."], _agent.Prompts);
    }

    private const string CommittedConfig = """
        build:
          command: b
        agent:
          profiles:
            gate:
              access: read
              files: committed
        """;

    private async Task<int> RunCommittedAsync((string? Path, string? Error) view)
    {
        _project.WriteFile(".magnaflow/actions.yml", "actions:\n  ask:\n    prompt: Judge the item.\n    profile: gate\n");
        _project.WriteFile(".magnaflow/config.yml", CommittedConfig);
        var runner = new ActionRunner(_git, _processes, _ => _agent, _project.Root, _output.Add, _errors.Add, () => _now, isWindows: false,
            prepareCommittedView: root => { Assert.Equal(_project.Root, root); return Task.FromResult(view); });
        return await runner.RunAsync("ask", "manual");
    }

    [Fact]
    public async Task A_profile_with_files_committed_starts_the_agent_in_the_view()
    {
        var view = Path.Combine(_project.Root, ".magnaflow", "committed");

        var exit = await RunCommittedAsync((view, null));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal([view], _agent.WorkingDirectories);
        // The log and last.yml stay in the project root.
        Assert.True(File.Exists(LogPath("ask")));
    }

    [Fact]
    public async Task A_view_that_cannot_be_prepared_fails_the_action_before_the_agent_runs()
    {
        var exit = await RunCommittedAsync((null, "git rev-parse HEAD failed: not a git repository"));

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Empty(_agent.Prompts);
        var log = File.ReadAllText(LogPath("ask"));
        Assert.Contains("the committed files could not be prepared: git rev-parse HEAD failed: not a git repository", log);
        Assert.Contains("action ask: failed (committed files not prepared)", _output.Last());
    }

    [Fact]
    public async Task A_profile_without_files_starts_the_agent_in_the_project_root()
    {
        await RunAskAsync("    profile: gate\n");

        Assert.Equal([_project.Root], _agent.WorkingDirectories);
    }

    [Fact]
    public async Task The_actions_own_timeout_wins_over_the_profiles()
    {
        var (_, seen) = await RunAskAsync("    profile: gate\n    timeout_minutes: 9\n");

        Assert.Equal(TimeSpan.FromMinutes(9), seen!.AgentTimeout);
    }

    [Fact]
    public async Task A_prompt_action_without_a_profile_keeps_the_agent_args()
    {
        var (_, seen) = await RunAskAsync("");

        Assert.Equal(["--permission-mode", "bypassPermissions"], seen!.AgentArgs);
        Assert.Equal(TimeSpan.FromMinutes(ActionsFile.DefaultTimeoutMinutes), seen.AgentTimeout);
    }

    [Fact]
    public async Task An_unknown_profile_is_a_usage_error_and_runs_nothing()
    {
        var (exit, seen) = await RunAskAsync("    profile: nope\n");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Null(seen);
        Assert.Contains("action 'ask': profile 'nope' is not a profile in agent.profiles", _errors.Single());
        Assert.Empty(_agent.Prompts);
    }

    [Fact]
    public async Task An_invalid_profile_in_config_is_a_usage_error()
    {
        var (exit, _) = await RunAskAsync("    profile: gate\n", "build:\n  command: b\nagent:\n  profiles:\n    gate:\n      access: nope\n");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Contains("agent.profiles.gate.access must be read or write", _errors.Single());
    }

    [Fact]
    public async Task A_prompt_action_needs_a_valid_config()
    {
        File.Delete(Path.Combine(_project.Root, ".magnaflow", "config.yml"));

        var exit = await Runner().RunAsync("ask", "manual");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Empty(_agent.Prompts);
    }

    [Fact]
    public async Task An_unavailable_agent_is_an_environment_error()
    {
        _agent.Available = false;

        Assert.Equal(ExitCodes.EnvironmentError, await Runner().RunAsync("ask", "manual"));
    }

    // --- condition (docs/specs/concepts/actions.md#condition) ---

    private void WriteConditionActions() => _project.WriteFile(".magnaflow/actions.yml", """
        actions:
          hello:
            script: tools/hello
            args: ["a", "b"]
            every_minutes: 5
            condition: tools/check
            condition_args: ["16", "dream:"]
          ask:
            prompt: Dream.
            at: "03:00"
            condition: tools/check
        """);

    private string ConditionPath => Path.Combine(_project.Root, "tools", "check");

    private void WithCondition(int exitCode, string stdout = "", bool timedOut = false)
    {
        WriteConditionActions();
        _project.WriteFile("tools/check", "#!/bin/sh\nexit 0\n");
        _processes.EchoExecutableStdOut = true;
        _processes.ExecutableResults.Enqueue(new ProcessResult(exitCode, stdout, "", timedOut));
    }

    [Fact]
    public async Task A_holding_condition_runs_the_action_in_one_log_block_condition_output_first()
    {
        WithCondition(0, "3 commits in the last 16h (0 ignored)");
        _processes.ExecutableResults.Enqueue(new ProcessResult(0, "hi", "", false));

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal([ConditionPath, Path.Combine(_project.Root, "tools", "hello")], _processes.ExecutableCalls.Select(c => c.Executable));
        Assert.Equal(["16", "dream:"], _processes.ExecutableCalls[0].Arguments);
        Assert.Equal(TimeSpan.FromSeconds(30), _processes.ExecutableTimeouts[0]);
        var lines = File.ReadAllLines(LogPath("hello"));
        Assert.Single(lines, l => l.StartsWith("=== action hello"));
        Assert.StartsWith("=== action hello (schedule)", lines[0]);
        Assert.Equal("3 commits in the last 16h (0 ignored)", lines[1]);
        Assert.Equal("hi", lines[2]);
        Assert.StartsWith("=== result: ok", lines[^1]);
        Assert.DoesNotContain(_output, l => l.Contains("3 commits")); // condition output goes to the log only
        Assert.Equal("action hello (schedule): started", _output[0]);
        Assert.Equal("ok", ActionLastRun.Load(_project.Root, "hello").Result);
    }

    [Fact]
    public async Task Condition_exit_1_skips_with_exit_0_and_keeps_the_last_run()
    {
        new ActionLastRun(_now.AddDays(-1), "schedule", "ok", 30, null, null, null, null).Save(_project.Root, "hello");
        WithCondition(1, "no commits in the last 16h (2 ignored)");

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(["skipped: condition"], _output);
        Assert.Equal([ConditionPath], _processes.ExecutableCalls.Select(c => c.Executable));
        var lines = File.ReadAllLines(LogPath("hello"));
        Assert.Equal("no commits in the last 16h (2 ignored)", lines[1]);
        Assert.Equal("=== result: skipped (condition) — 0s ===", lines[^1]);
        var last = ActionLastRun.Load(_project.Root, "hello");
        Assert.Equal((_now, "condition"), (last.SkippedAt, last.Skipped));
        Assert.Equal((_now.AddDays(-1), "ok"), (last.RunAt, last.Result));
    }

    [Fact]
    public async Task A_condition_on_a_prompt_action_skips_before_the_agent()
    {
        WithCondition(1);

        Assert.Equal(ExitCodes.Success, await Runner().RunAsync("ask", "schedule"));
        Assert.Empty(_agent.Prompts);
    }

    [Theory]
    [InlineData(2, false, "condition error (exit 2)")]
    [InlineData(-1, true, "condition error (timeout)")]
    public async Task Any_other_condition_outcome_is_a_condition_error(int exitCode, bool timedOut, string reason)
    {
        WithCondition(exitCode, timedOut: timedOut);

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal(["skipped: " + reason], _output);
        Assert.Single(_processes.ExecutableCalls);
        Assert.StartsWith($"=== result: {reason}", File.ReadAllLines(LogPath("hello"))[^1]);
        Assert.Equal(reason, ActionLastRun.Load(_project.Root, "hello").Skipped);
    }

    [Fact]
    public async Task A_condition_that_cannot_start_is_exit_minus_1()
    {
        WithCondition(0);
        _processes.NextExecutableThrows = new InvalidOperationException("boom");

        Assert.Equal(ExitCodes.TaskFailed, await Runner().RunAsync("hello", "schedule"));
        Assert.Equal(["skipped: condition error (exit -1)"], _output);
    }

    [Fact]
    public async Task A_missing_condition_is_a_condition_error_listing_the_paths_tried()
    {
        WriteConditionActions();

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal(["skipped: condition error (not found)"], _output);
        Assert.Empty(_processes.ExecutableCalls);
        var log = File.ReadAllText(LogPath("hello"));
        Assert.Contains($"condition not found: tried {ConditionPath}, {ConditionPath}.sh", log);
        Assert.Equal("condition error (not found)", ActionLastRun.Load(_project.Root, "hello").Skipped);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("conflict")]
    public async Task Manual_and_conflict_never_run_the_condition(string trigger)
    {
        WriteConditionActions(); // the condition does not even resolve: it must not matter

        var exit = await Runner().RunAsync("hello", trigger);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal([Path.Combine(_project.Root, "tools", "hello")], _processes.ExecutableCalls.Select(c => c.Executable));
        Assert.Null(ActionLastRun.Load(_project.Root, "hello").SkippedAt);
    }

    [Fact]
    public async Task A_dirty_tree_refuses_before_the_condition()
    {
        WithCondition(1);
        _git.Clean = false;

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.PreconditionRefused, exit);
        Assert.Empty(_processes.ExecutableCalls);
        Assert.False(File.Exists(LogPath("hello")));
        var last = ActionLastRun.Load(_project.Root, "hello");
        Assert.Null(last.SkippedAt);
        Assert.Equal("the working tree is dirty", last.Refused);
    }

    [Fact]
    public async Task Without_a_condition_a_scheduled_run_is_unchanged()
    {
        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Single(_processes.ExecutableCalls);
        Assert.Equal("action hello (schedule): started", _output[0]);
        var lines = File.ReadAllLines(LogPath("hello"));
        Assert.Equal(2, lines.Length);
        Assert.DoesNotContain("skipped", File.ReadAllText(ActionLastRun.PathFor(_project.Root, "hello")));
    }

    private void WriteTreeNone() => _project.WriteFile(".magnaflow/actions.yml", "actions:\n  hello:\n    script: tools/hello\n    tree: none\n");

    [Fact]
    public async Task Tree_none_is_not_refused_by_a_running_command_or_a_dirty_tree()
    {
        WriteTreeNone();
        _project.WriteCmd("0001-busy", TempProject.CmdMarkdown(status: "running"));
        _git.Clean = false;

        var exit = await Runner().RunAsync("hello", "schedule");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Single(_processes.ExecutableCalls);
        Assert.Equal("action hello: ok — 0s", _output[^1]);
        Assert.Null(ActionLastRun.Load(_project.Root, "hello").Refused);
    }

    [Fact]
    public async Task Tree_none_on_a_tree_that_was_dirty_before_is_not_judged_after()
    {
        WriteTreeNone();
        _git.Clean = false;

        Assert.Equal(ExitCodes.Success, await Runner().RunAsync("hello", "manual"));
        Assert.Equal("ok", ActionLastRun.Load(_project.Root, "hello").Result);
    }

    [Fact]
    public async Task Tree_none_is_not_judged_while_a_command_runs_after_it()
    {
        WriteTreeNone();
        _processes.OnExecutable = _ =>
        {
            _project.WriteCmd("0001-busy", TempProject.CmdMarkdown(status: "running"));
            _git.Clean = false;
        };

        Assert.Equal(ExitCodes.Success, await Runner().RunAsync("hello", "manual"));
    }

    [Fact]
    public async Task Tree_none_that_dirties_a_clean_idle_tree_has_failed()
    {
        WriteTreeNone();
        _processes.OnExecutable = _ => _git.Clean = false;

        var exit = await Runner().RunAsync("hello", "manual");

        Assert.Equal(ExitCodes.TaskFailed, exit);
        Assert.Equal("failed (left the tree dirty)", ActionLastRun.Load(_project.Root, "hello").Result);
    }

    [Fact]
    public async Task A_tree_none_prompt_with_a_read_profile_runs_beside_a_running_command()
    {
        _project.WriteCmd("0001-busy", TempProject.CmdMarkdown(status: "running"));

        var (exit, seen) = await RunAskAsync("    profile: gate\n    tree: none\n");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.NotNull(seen);
    }

    [Fact]
    public async Task A_tree_none_prompt_without_a_profile_is_a_usage_error()
    {
        var (exit, seen) = await RunAskAsync("    tree: none\n");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Null(seen);
        Assert.Contains("action 'ask': tree none on a prompt action needs a profile with access: read", _errors.Single());
    }

    [Fact]
    public async Task A_tree_none_prompt_with_a_write_profile_is_a_usage_error()
    {
        var (exit, seen) = await RunAskAsync("    profile: gate\n    tree: none\n",
            "build:\n  command: b\nagent:\n  profiles:\n    gate:\n      access: write\n");

        Assert.Equal(ExitCodes.UsageError, exit);
        Assert.Null(seen);
        Assert.Contains("tree none on a prompt action needs a profile with access: read; profile 'gate' has access: write", _errors.Single());
    }
}

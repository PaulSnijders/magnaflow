using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Config;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The chat's argv with and without a `chat` profile
/// (docs/specs/cockpit/chat.md "Read-only by construction").</summary>
public class ClaudeChatRunnerTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly FakeProcessRunner _processes = new();

    public void Dispose() => _project.Dispose();

    private static readonly string[] Fixed = ["-p", "--output-format", "stream-json", "--verbose", "--permission-mode", "plan"];

    private static readonly string[] ReadFlags =
        ["--restricted", "--permission-mode", "plan", "--tools", "Read,Grep,Glob", "--strict-mcp-config", "--permission-prompts", "none"];

    /// <summary>Without a profile plan mode is not in the fixed head: it closes the argv.</summary>
    private static readonly string[] Head = ["-p", "--output-format", "stream-json", "--verbose"];

    private static readonly string[] Plan = ["--permission-mode", "plan"];

    private Task<ChatRunResult> RunAsync(string? resume = null, string[]? machineArgs = null) =>
        new ClaudeChatRunner(_processes, new ChatConfig { Args = machineArgs ?? ["--model", "machine"] })
            .RunAsync(_project.Root, "hi", resume, _ => { });

    [Fact]
    public async Task Without_a_chat_profile_the_machine_args_are_used_as_before()
    {
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\nagent:\n  profiles:\n    gate:\n      access: read\n");

        await RunAsync("abc");

        Assert.Equal([.. Head, "--resume", "abc", "--model", "machine", .. Plan], _processes.Calls.Single().Arguments);
    }

    [Fact]
    public async Task Without_a_config_file_or_with_broken_yaml_nothing_changes()
    {
        await RunAsync();
        _project.WriteFile(".magnaflow/config.yml", "agent: [unclosed");
        await RunAsync();

        Assert.All(_processes.Calls, c => Assert.Equal([.. Head, "--model", "machine", .. Plan], c.Arguments));
    }

    [Fact]
    public async Task Without_a_profile_a_permission_mode_in_the_machine_args_is_dropped()
    {
        await RunAsync(machineArgs: ["--permission-mode", "bypassPermissions", "--model", "x"]);

        var argv = _processes.Calls.Single().Arguments;
        Assert.Equal([.. Head, "--model", "x", .. Plan], argv);
        Assert.Single(argv, a => a.StartsWith("--permission-mode", StringComparison.Ordinal));
        Assert.DoesNotContain("bypassPermissions", argv);
    }

    [Fact]
    public async Task The_equals_form_is_dropped_too()
    {
        await RunAsync("abc", ["--model", "x", "--permission-mode=acceptEdits", "--effort", "high"]);

        Assert.Equal([.. Head, "--resume", "abc", "--model", "x", "--effort", "high", .. Plan], _processes.Calls.Single().Arguments);
    }

    [Fact]
    public void Every_dropped_value_is_reported_and_other_flags_are_kept_as_written()
    {
        var (kept, dropped) = ClaudeChatRunner.WithoutPermissionMode(
            ["--permission-mode-x", "a", "--permission-mode", "--model", "--permission-mode=dontAsk", "x", "--permission-mode"]);

        Assert.Equal(["--permission-mode-x", "a", "x"], kept);
        Assert.Equal(["--model", "dontAsk", ""], dropped);
    }

    [Fact]
    public void The_startup_notice_names_the_dropped_value_and_is_absent_without_one()
    {
        Assert.Null(ClaudeChatRunner.DroppedPermissionModeNotice(["--model", "x"]));
        Assert.Equal(
            "config notice: cockpit.chat.args: dropped --permission-mode bypassPermissions; the chat always runs in plan mode",
            ClaudeChatRunner.DroppedPermissionModeNotice(["--permission-mode", "bypassPermissions", "--model", "x"]));
    }

    [Fact]
    public async Task A_chat_profile_replaces_the_machine_args_with_the_read_flags()
    {
        _project.WriteFile("docs/agents/chat.md", "Be brief.");
        _project.WriteFile(".magnaflow/config.yml", """
            agent:
              args: ["--permission-mode", "bypassPermissions"]
              profiles:
                chat:
                  access: read
                  instructions: docs/agents/chat.md
                  commands: ["magnaboard"]
                  args: ["--model", "sonnet"]
            """);

        await RunAsync("abc");

        Assert.Equal(
            [.. Fixed, "--resume", "abc", "--model", "sonnet",
             "--append-system-prompt-file", Path.GetFullPath(Path.Combine(_project.Root, "docs/agents/chat.md")),
             .. ReadFlags],
            _processes.Calls.Single().Arguments);
    }

    [Fact]
    public async Task A_write_chat_profile_still_runs_read_only_without_its_args()
    {
        _project.WriteFile(".magnaflow/config.yml",
            "agent:\n  profiles:\n    chat:\n      access: write\n      args: [\"--add-dir\", \"/tmp\"]\n");

        await RunAsync();

        Assert.Equal([.. Fixed, .. ReadFlags], _processes.Calls.Single().Arguments);
    }

    [Fact]
    public async Task An_invalid_chat_profile_starts_no_agent()
    {
        _project.WriteFile(".magnaflow/config.yml",
            "agent:\n  profiles:\n    chat:\n      access: read\n      args: [\"--permission-mode\", \"bypassPermissions\"]\n");

        var result = await RunAsync("abc");

        Assert.Empty(_processes.Calls);
        Assert.Null(result.FinalText);
        Assert.Contains("agent.profiles.chat.args: '--permission-mode' is not allowed", result.ConfigError);
    }

    [Fact]
    public async Task Profiles_that_are_not_a_mapping_start_no_agent()
    {
        _project.WriteFile(".magnaflow/config.yml", "agent:\n  profiles: [chat]\n");

        var result = await RunAsync();

        Assert.Empty(_processes.Calls);
        Assert.Contains("agent.profiles must be a mapping", result.ConfigError);
    }

    private const string TwoProfiles = """
        agent:
          profiles:
            chat:
              access: read
              args: ["--model", "sonnet"]
            helper:
              access: read
              commands: ["magnaboard"]
              timeout_minutes: 2
            fixer:
              access: write
        """;

    private Task<ChatRunResult> RunAsAsync(string profile) =>
        ((IChatRunner)new ClaudeChatRunner(_processes, new ChatConfig { Args = ["--model", "machine"] }))
            .RunAsync(_project.Root, "hi", null, profile, _ => { });

    [Fact]
    public async Task A_named_profile_runs_under_its_own_read_flags_in_plan_mode_without_a_shell()
    {
        _project.WriteFile(".magnaflow/config.yml", TwoProfiles);

        await RunAsAsync("helper");

        var arguments = _processes.Calls.Single().Arguments;
        Assert.DoesNotContain("sonnet", arguments);
        Assert.DoesNotContain("machine", arguments);
        Assert.Equal(["--restricted", "--permission-mode", "plan", "--tools", "Read,Grep,Glob", "--strict-mcp-config", "--permission-prompts", "none"],
            arguments.Skip(arguments.Count - 8));
    }

    [Theory]
    [InlineData("fixer", "profile 'fixer' has access: write")]
    [InlineData("gone", "'gone' is not a valid profile")]
    public async Task A_named_profile_that_is_not_a_read_profile_starts_no_agent(string profile, string reason)
    {
        _project.WriteFile(".magnaflow/config.yml", TwoProfiles);

        var result = await RunAsAsync(profile);

        Assert.Empty(_processes.Calls);
        Assert.StartsWith("The chat did not run: ", result.ConfigError);
        Assert.Contains(reason, result.ConfigError);
    }
}

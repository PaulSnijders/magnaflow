using MagnaFlow.WorkerController.Agents;
using MagnaFlow.WorkerController.Config;

namespace MagnaFlow.WorkerController.Tests;

public class AgentProfilesTests : IDisposable
{
    private readonly TempProject _project = new();

    public void Dispose() => _project.Dispose();

    private (ProjectConfig? Config, string? Error) Load(string profilesYaml)
    {
        _project.WriteFile(".magnaflow/config.yml",
            "build:\n  command: b\nagent:\n  args: [\"--permission-mode\", \"bypassPermissions\"]\n  profiles:\n" + profilesYaml);
        return ProjectConfig.Load(_project.Root);
    }

    [Fact]
    public void A_config_without_profiles_has_none()
    {
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\nagent:\n  command: claude\n");

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.Empty(config!.Profiles);
    }

    [Fact]
    public void Parses_profiles_in_file_order()
    {
        _project.WriteFile("docs/agents/chat.md", "Be brief.");

        var (config, error) = Load("""
                chat:
                  access: read
                  instructions: ./docs\agents/chat.md
                  args: ["--model", "sonnet"]
                  timeout_minutes: 5
                gate:
                  access: read
                  commands: ["magnaboard"]
                fixer:
                  access: write
                  args: ["--effort", "high", "--add-dir", "/tmp"]
            """);

        Assert.Null(error);
        Assert.Equal(["chat", "gate", "fixer"], config!.Profiles.Select(p => p.Name));
        var chat = config.Profiles[0];
        Assert.True(chat.ReadOnly);
        Assert.Equal("docs/agents/chat.md", chat.Instructions);
        Assert.Equal(["--model", "sonnet"], chat.Args);
        Assert.Equal(5, chat.TimeoutMinutes);
        Assert.Equal(["magnaboard"], config.Profiles[1].Commands);
        Assert.False(config.Profiles[2].ReadOnly);
        Assert.Null(config.Profiles[2].TimeoutMinutes);
    }

    [Fact]
    public void Files_committed_is_parsed_and_absent_is_the_project_directory()
    {
        var (config, error) = Load("""
                chat:
                  access: read
                app-chat:
                  access: read
                  files: committed
            """);

        Assert.Null(error);
        Assert.False(config!.Profiles[0].CommittedFiles);
        Assert.True(config.Profiles[1].CommittedFiles);
        // `files` changes the directory the agent starts in, never a flag.
        Assert.Equal(
            AgentProfiles.Argv(config.Profiles[0], config.AgentArgs, _project.Root, chat: false),
            AgentProfiles.Argv(config.Profiles[1], config.AgentArgs, _project.Root, chat: false));
    }

    [Theory]
    [InlineData("    Bad_Name:\n      access: read\n", "agent.profiles.Bad_Name: the name must match")]
    [InlineData("    chat: read\n", "agent.profiles.chat must be a mapping")]
    [InlineData("    chat:\n      commands: []\n", "agent.profiles.chat.access must be read or write")]
    [InlineData("    chat:\n      access: admin\n", "agent.profiles.chat.access must be read or write")]
    [InlineData("    chat:\n      access: read\n      acess: write\n", "agent.profiles.chat has unknown key(s) acess")]
    [InlineData("    chat:\n      access: read\n      files: tracked\n", "agent.profiles.chat.files must be committed")]
    [InlineData("    chat:\n      access: read\n      files: [committed]\n", "agent.profiles.chat.files must be committed")]
    [InlineData("    chat:\n      access: write\n      files: committed\n", "agent.profiles.chat.files is only for access: read")]
    [InlineData("    chat:\n      access: read\n      instructions: docs/missing.md\n", "agent.profiles.chat.instructions 'docs/missing.md' does not exist")]
    [InlineData("    chat:\n      access: read\n      instructions: /etc/passwd\n", "agent.profiles.chat.instructions '/etc/passwd' is absolute")]
    [InlineData("    chat:\n      access: read\n      instructions: ../other/x.md\n", "agent.profiles.chat.instructions '../other/x.md' contains '..'")]
    [InlineData("    chat:\n      access: read\n      instructions: \"\"\n", "agent.profiles.chat.instructions must name a file")]
    [InlineData("    gate:\n      access: read\n      commands: magnaboard\n", "agent.profiles.gate.commands must be a list")]
    [InlineData("    gate:\n      access: read\n      commands: [\"magnaboard list\"]\n", "agent.profiles.gate.commands: 'magnaboard list' must be a bare command name")]
    [InlineData("    gate:\n      access: read\n      commands: [\"/usr/bin/magnaboard\"]\n", "must be a bare command name")]
    [InlineData("    gate:\n      access: write\n      commands: [\"magnaboard\"]\n", "agent.profiles.gate.commands is only for access: read")]
    [InlineData("    chat:\n      access: read\n      args: [\"--permission-mode\", \"bypassPermissions\"]\n", "agent.profiles.chat.args: '--permission-mode' is not allowed with access: read")]
    [InlineData("    chat:\n      access: read\n      args: [\"--tools=Bash\"]\n", "agent.profiles.chat.args: '--tools' is not allowed")]
    [InlineData("    chat:\n      access: read\n      args: [\"--allowedTools\", \"Write\"]\n", "'--allowedTools' is not allowed")]
    [InlineData("    chat:\n      access: read\n      args: [\"--dangerously-skip-permissions\"]\n", "'--dangerously-skip-permissions' is not allowed")]
    [InlineData("    chat:\n      access: read\n      timeout_minutes: 0\n", "agent.profiles.chat.timeout_minutes must be at least 1")]
    [InlineData("    chat:\n      access: read\n      timeout_minutes: soon\n", "agent.profiles.chat.timeout_minutes must be at least 1")]
    public void An_invalid_profile_makes_the_config_malformed(string profilesYaml, string expected)
    {
        var (config, error) = Load(profilesYaml);

        Assert.Null(config);
        Assert.Contains("has an invalid value: ", error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Profiles_that_are_not_a_mapping_are_malformed()
    {
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\nagent:\n  profiles: [chat]\n");

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(config);
        Assert.Contains("agent.profiles must be a mapping of profile names", error);
    }

    private static AgentProfile Profile(bool readOnly, string[]? commands = null, string[]? args = null, string? instructions = null) =>
        new("p", readOnly, instructions, commands ?? [], args ?? [], null);

    [Fact]
    public void A_read_profile_is_its_args_then_the_fixed_flags()
    {
        var argv = AgentProfiles.Argv(Profile(true, args: ["--model", "sonnet"]), ["--permission-mode", "bypassPermissions"], _project.Root, chat: false);

        Assert.Equal(
            ["--model", "sonnet", "--restricted", "--permission-mode", "dontAsk", "--tools", "Read,Grep,Glob",
             "--strict-mcp-config", "--permission-prompts", "none"],
            argv);
    }

    [Fact]
    public void A_read_profile_with_commands_gets_a_shell_for_those_names_only()
    {
        var argv = AgentProfiles.Argv(Profile(true, commands: ["magnaboard", "gh"]), [], _project.Root, chat: false);

        Assert.Equal(
            ["--restricted", "--permission-mode", "dontAsk", "--tools", "Read,Grep,Glob,Bash",
             "--allowedTools", "Bash(magnaboard *)", "--allowedTools", "Bash(gh *)",
             "--strict-mcp-config", "--permission-prompts", "none"],
            argv);
    }

    [Fact]
    public void Instructions_are_passed_as_an_absolute_file()
    {
        var argv = AgentProfiles.Argv(Profile(true, instructions: "docs/agents/chat.md"), [], _project.Root, chat: false);

        Assert.Equal("--append-system-prompt-file", argv[0]);
        Assert.Equal(Path.GetFullPath(Path.Combine(_project.Root, "docs/agents/chat.md")), argv[1]);
        Assert.Equal("--restricted", argv[2]);
    }

    [Fact]
    public void A_write_profile_is_the_agent_args_plus_its_own()
    {
        var argv = AgentProfiles.Argv(Profile(false, args: ["--effort", "high"]), ["--permission-mode", "bypassPermissions"], _project.Root, chat: false);

        Assert.Equal(["--permission-mode", "bypassPermissions", "--effort", "high"], argv);
    }

    [Fact]
    public void The_chat_is_plan_mode_without_a_shell_whatever_the_profile()
    {
        var read = AgentProfiles.Argv(Profile(true, commands: ["magnaboard"], args: ["--model", "sonnet"]), ["--x"], _project.Root, chat: true);
        var write = AgentProfiles.Argv(Profile(false, args: ["--add-dir", "/tmp"]), ["--permission-mode", "bypassPermissions"], _project.Root, chat: true);

        string[] fixedFlags = ["--restricted", "--permission-mode", "plan", "--tools", "Read,Grep,Glob", "--strict-mcp-config", "--permission-prompts", "none"];
        Assert.Equal(["--model", "sonnet", .. fixedFlags], read);
        Assert.Equal(fixedFlags, write);
    }
}

using MagnaFlow.WorkerController.Config;

namespace MagnaFlow.WorkerController.Tests;

public class ProjectConfigTests : IDisposable
{
    private readonly TempProject _project = new();

    [Fact]
    public void Load_ReadsFullConfig()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: dotnet build src
            test:
              command: dotnet test tests
            defaults:
              max_attempts: 5
              command_timeout_minutes: 10
            agent:
              command: claude
              args: [--dangerously-skip-permissions]
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.NotNull(config);
        Assert.Equal(["dotnet build src"], config.BuildCommands);
        Assert.Equal(["dotnet test tests"], config.TestCommands);
        Assert.Equal(5, config.MaxAttempts);
        Assert.Equal(TimeSpan.FromMinutes(10), config.CommandTimeout);
        Assert.Equal("claude", config.AgentCommand);
        Assert.Equal(["--dangerously-skip-permissions"], config.AgentArgs);
    }

    [Fact]
    public void Load_IgnoresAnAppsSection_SameConfigAsWithoutIt()
    {
        // machine-config.md#apps: the reserved apps: section is for apps that serve the project;
        // mf-worker never reads it, so it must load exactly as the same file without it.
        const string baseYaml = """
            build:
              command: make
            test:
              commands:
                - make test
                - run: npm --prefix web test
                  paths: [web/]
            defaults:
              max_attempts: 4
            agent:
              command: claude
              args: [--verbose]
            run:
              services:
                - name: web
                  command: bin/web
            hooks:
              timeout_minutes: 7

            """;
        const string apps = """
            apps:
              thething:
                grens: standaard
                bells: { Beoordelen: gate-pm, Plan: gate-plan }
                gates: { pm: true, tech: false }
                lanes:
                  - name: a
                    on: [true, false]
                  - [1, 2, { deep: yes }]
              other: [x, y]
            """;

        _project.WriteFile(".magnaflow/config.yml", baseYaml);
        var (without, withoutError) = ProjectConfig.Load(_project.Root);
        _project.WriteFile(".magnaflow/config.yml", baseYaml + apps);
        var (with, withError) = ProjectConfig.Load(_project.Root);

        Assert.Null(withoutError);
        Assert.Null(withError);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(without), System.Text.Json.JsonSerializer.Serialize(with));
        Assert.Equal(4, with!.MaxAttempts);
        Assert.Equal(2, with.TestCommands.Count);
    }

    [Fact]
    public void Load_AppliesDefaultsForOptionalSections()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: make
            test:
              command: make test
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.Equal(3, config!.MaxAttempts);
        Assert.Equal(TimeSpan.FromMinutes(30), config.CommandTimeout);
        Assert.Equal("claude", config.AgentCommand);
        Assert.Empty(config.AgentArgs);
        Assert.Equal("mf-run", config.RunCommand);
        Assert.False(config.HasRunServices);
    }

    [Fact]
    public void Load_DetectsRunServicesAndCustomRunCommand()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: make
            test:
              command: make test
            run:
              command: /path/to/mf-run
              services:
                - name: web
                  command: bin/web.exe
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.True(config!.HasRunServices);
        Assert.Equal("/path/to/mf-run", config.RunCommand);
    }

    [Fact]
    public void Load_DetectsRunStable()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: make
            test:
              command: make test
            run:
              stable:
                publish: publish
                command: App.exe
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.True(config!.HasRunStable);
        Assert.False(config.HasRunServices);
    }

    [Fact]
    public void Load_NoRunStableByDefault()
    {
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: make\ntest:\n  command: make test\nrun:\n  services:\n    - name: web\n      command: w.exe\n");

        var (config, _) = ProjectConfig.Load(_project.Root);

        Assert.False(config!.HasRunStable);
    }

    [Fact]
    public void Load_EmptyRunServicesListMeansNoRunServices()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: make
            test:
              command: make test
            run:
              services: []
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.False(config!.HasRunServices);
    }

    [Fact]
    public void Load_ListsMissingRequiredFields()
    {
        _project.WriteFile(".magnaflow/config.yml", "defaults:\n  max_attempts: 2\n");

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(config);
        Assert.Contains("build.command", error);
        Assert.DoesNotContain("test.command", error); // test: is optional (0032)
    }

    // --- Optional test gate and agent timeout (0032) ---

    private (ProjectConfig? Config, string? Error) LoadYaml(string yaml)
    {
        _project.WriteFile(".magnaflow/config.yml", yaml);
        return ProjectConfig.Load(_project.Root);
    }

    [Fact]
    public void Load_WithoutTestKey_HasNoTestCommands()
    {
        var (config, error) = LoadYaml("build:\n  command: make\n");

        Assert.Null(error);
        Assert.Empty(config!.TestCommands);
    }

    [Theory]
    [InlineData("test:\n  commands: []\n", "test.commands is empty")]
    [InlineData("test:\n", "test.command or test.commands")]
    [InlineData("test: null\n", "test.command or test.commands")]
    [InlineData("test: {}\n", "test.command or test.commands")]
    [InlineData("test:\n  command: \"  \"\n", "test.command or test.commands")]
    public void Load_WithPresentButUnusableTestKey_IsMalformed(string testYaml, string expected)
    {
        var (config, error) = LoadYaml("build:\n  command: make\n" + testYaml);

        Assert.Null(config);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Load_WithoutBuild_IsStillMalformed()
    {
        var (config, error) = LoadYaml("test:\n  command: t\n");

        Assert.Null(config);
        Assert.Contains("build.command or build.commands", error);
    }

    [Fact]
    public void Load_AgentTimeoutUnset_DefaultsTo30()
    {
        var (config, _) = LoadYaml("build:\n  command: make\n");

        Assert.Equal(TimeSpan.FromMinutes(30), config!.AgentTimeout);
    }

    [Fact]
    public void Load_AgentTimeoutUnset_FallsBackToCommandTimeout()
    {
        var (config, _) = LoadYaml("build:\n  command: make\ndefaults:\n  command_timeout_minutes: 45\n");

        Assert.Equal(TimeSpan.FromMinutes(45), config!.AgentTimeout);
        Assert.Equal(TimeSpan.FromMinutes(45), config.CommandTimeout);
    }

    [Fact]
    public void Load_AgentTimeoutSet_IsIndependentOfCommandTimeout()
    {
        var (config, _) = LoadYaml("build:\n  command: make\ndefaults:\n  command_timeout_minutes: 20\n  agent_timeout_minutes: 60\n");

        Assert.Equal(TimeSpan.FromMinutes(60), config!.AgentTimeout);
        Assert.Equal(TimeSpan.FromMinutes(20), config.CommandTimeout);
    }

    [Fact]
    public void Load_AgentTimeoutBelowOne_IsMalformed()
    {
        var (config, error) = LoadYaml("build:\n  command: make\ndefaults:\n  agent_timeout_minutes: 0\n");

        Assert.Null(config);
        Assert.Contains("defaults.agent_timeout_minutes", error);
    }

    [Fact]
    public void Load_NoHooks_HasNoAfterRunHook()
    {
        var (config, _) = LoadYaml("build:\n  command: make\n");

        Assert.Null(config!.AfterRunHook);
        Assert.Equal(TimeSpan.FromMinutes(5), config.HookTimeout);
    }

    [Fact]
    public void Load_Hooks_ReadsAfterRunAndTimeout()
    {
        var (config, _) = LoadYaml("build:\n  command: make\nhooks:\n  after_run: scripts/hooks/after-run\n  timeout_minutes: 2\n");

        Assert.Equal("scripts/hooks/after-run", config!.AfterRunHook);
        Assert.Equal(TimeSpan.FromMinutes(2), config.HookTimeout);
        Assert.Equal("scripts/hooks/after-run", config.WithAgentTimeout(TimeSpan.FromMinutes(7)).AfterRunHook);
    }

    [Fact]
    public void Load_HookTimeoutBelowOne_IsMalformed()
    {
        var (config, error) = LoadYaml("build:\n  command: make\nhooks:\n  timeout_minutes: 0\n");

        Assert.Null(config);
        Assert.Contains("hooks.timeout_minutes", error);
    }

    [Fact]
    public void WithAgentTimeout_SetsOnlyTheAgentTimeout()
    {
        var (config, _) = LoadYaml("build:\n  command: make\ndefaults:\n  command_timeout_minutes: 20\n");

        var changed = config!.WithAgentTimeout(TimeSpan.FromMinutes(7));

        Assert.Equal(TimeSpan.FromMinutes(7), changed.AgentTimeout);
        Assert.Equal(TimeSpan.FromMinutes(20), changed.CommandTimeout);
    }

    [Fact]
    public void Load_FailsWhenFileAbsent()
    {
        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(config);
        Assert.Contains("no project configuration", error);
    }

    [Fact]
    public void Load_ParsesCommandsListForBuildAndTest()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              commands:
                - dotnet build web/Wozzol.sln
                - npm --prefix wozzol-ionic run build
            test:
              commands:
                - dotnet test web/Wozzol.Tests/Wozzol.Tests.csproj
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(error);
        Assert.Equal(["dotnet build web/Wozzol.sln", "npm --prefix wozzol-ionic run build"], config!.BuildCommands);
        Assert.Equal(["dotnet test web/Wozzol.Tests/Wozzol.Tests.csproj"], config.TestCommands);
    }

    [Fact]
    public void Load_RejectsBothCommandAndCommandsForTheSameSection()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              command: dotnet build
              commands:
                - dotnet build
            test:
              command: dotnet test
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(config);
        Assert.Contains("build.command and build.commands are both set", error);
    }

    [Fact]
    public void Load_RejectsEmptyCommandsList()
    {
        _project.WriteFile(".magnaflow/config.yml",
            """
            build:
              commands: []
            test:
              command: dotnet test
            """);

        var (config, error) = ProjectConfig.Load(_project.Root);

        Assert.Null(config);
        Assert.Contains("build.commands is empty", error);
    }

    public void Dispose() => _project.Dispose();
}

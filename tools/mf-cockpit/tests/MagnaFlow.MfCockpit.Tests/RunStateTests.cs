using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Evidence;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Prompts;
using MagnaFlow.MfCockpit.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The cockpit's reading of a worker's state.yml (docs/specs/concepts/evidence-layout.md
/// #state-yml): live, interrupted or unclaimed, and what follows from it for the duration, the
/// attention list, the lane row, the command page's run line and Reset to ready.</summary>
public class RunStateTests : IDisposable
{
    private const string Id = "0005-fix-lava";
    private const int Pid = 48213;
    private static readonly DateTimeOffset Started = new(2026, 12, 9, 12, 46, 10, TimeSpan.Zero);

    private readonly TempProject _project = new();
    private readonly string _configPath;
    private readonly FakeProcessProbe _probe = new();
    private readonly FakeProcessRunner _runner = new();
    private readonly FakeClock _clock = new();

    public RunStateTests()
    {
        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        File.WriteAllText(_configPath,
            $"cockpit:\n  projects:\n    - name: proj\n      path: {_project.Root.Replace("\\", "/")}\n  worker:\n    command: my-worker\n");
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private void WriteState(string phase = "agent", int attempt = 1, DateTimeOffset? started = null) =>
        _project.WriteEvidence(Id, "state.yml",
            $"pid: {Pid}\n" +
            $"started: {(started ?? Started).UtcDateTime.ToString("o", CultureInfo.InvariantCulture)}   # the worker's start time\n" +
            $"phase: {phase}\nattempt: {attempt}\nmax_attempts: 3\nphase_since: 2026-12-09T12:51:02Z\n");

    private CockpitFactory Factory() => new(_configPath, services =>
    {
        services.AddSingleton<IProcessProbe>(_probe);
        services.AddSingleton<IProcessRunner>(_runner);
        services.AddSingleton<IClock>(_clock);
    });

    // ---- the three states ----

    [Fact]
    public void Live_when_the_pid_exists_and_started_when_the_file_says()
    {
        WriteState();
        _probe.Processes[Pid] = Started.AddSeconds(1.5); // inside the ±2 s guard

        var state = EvidenceReader.RunState(_project.Root, Id, _probe);

        Assert.Equal(RunHolder.Live, state.Holder);
        Assert.Equal((Pid, "agent", 1, 3), (state.Pid, state.Phase, state.Attempt, state.MaxAttempts));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 51, 2, TimeSpan.Zero), state.PhaseSince);
    }

    [Fact]
    public void Interrupted_when_the_pid_is_gone()
    {
        WriteState();

        Assert.Equal(RunHolder.Interrupted, EvidenceReader.RunState(_project.Root, Id, _probe).Holder);
    }

    [Fact]
    public void Interrupted_when_the_pid_belongs_to_a_process_with_another_start_time()
    {
        WriteState();
        _probe.Processes[Pid] = Started.AddMinutes(10); // the PID was handed out again

        Assert.Equal(RunHolder.Interrupted, EvidenceReader.RunState(_project.Root, Id, _probe).Holder);
    }

    [Fact]
    public void Unclaimed_without_a_file()
    {
        _project.WriteEvidence(Id, "claude.log", "x\n");

        Assert.Equal(RunHolder.Unclaimed, EvidenceReader.RunState(_project.Root, Id, _probe).Holder);
    }

    [Theory]
    [InlineData("this is not: [yaml")]
    [InlineData("pid: abc\nstarted: 2026-12-09T12:46:10Z\n")]
    [InlineData("pid: 48213\n")]
    [InlineData("")]
    public void Unclaimed_when_the_file_names_no_process(string content)
    {
        _project.WriteEvidence(Id, "state.yml", content);
        _probe.Processes[Pid] = Started;

        Assert.Equal(RunHolder.Unclaimed, EvidenceReader.RunState(_project.Root, Id, _probe).Holder);
    }

    // ---- duration, attention ----

    [Fact]
    public void Duration_of_an_interrupted_run_stops_at_the_last_write()
    {
        var log = _project.WriteEvidence(Id, "claude.log",
            $"=== plan — {_clock.UtcNow.AddHours(-2).LocalDateTime:yyyy-MM-ddTHH:mm:ss} ===\n");
        File.SetLastWriteTimeUtc(log, _clock.UtcNow.AddHours(-2).AddSeconds(32).UtcDateTime);

        Assert.Equal(32, EvidenceReader.DurationSeconds(_project.Root, Id, running: true, _clock, interrupted: true));
        Assert.Equal(7200, EvidenceReader.DurationSeconds(_project.Root, Id, running: true, _clock));
    }

    [Fact]
    public void Attention_lists_an_interrupted_run_at_once()
    {
        _project.WriteCmd(Id, status: "running", title: "Fix lava");
        var log = _project.WriteEvidence(Id, "claude.log", "x\n");
        File.SetLastWriteTimeUtc(log, _clock.UtcNow.AddSeconds(-5).UtcDateTime); // far inside the 15 minutes
        WriteState();

        var item = Assert.Single(AttentionRules.Build(_project.Root, LaneScanner.Scan(_project.Root), _clock, _probe));

        Assert.Equal((Id, "running"), (item.Id, item.Status));
        Assert.StartsWith("interrupted", item.Reason);
    }

    [Fact]
    public void Attention_leaves_a_live_or_unclaimed_run_to_the_15_minute_rule()
    {
        _project.WriteCmd(Id, status: "running");
        _project.WriteCmd("0006-by-hand", status: "running");
        foreach (var id in new[] { Id, "0006-by-hand" })
            File.SetLastWriteTimeUtc(_project.WriteEvidence(id, "claude.log", "x\n"), _clock.UtcNow.AddSeconds(-5).UtcDateTime);
        WriteState();
        _probe.Processes[Pid] = Started;

        Assert.Empty(AttentionRules.Build(_project.Root, LaneScanner.Scan(_project.Root), _clock, _probe));
    }

    // ---- last step ----

    private static string ToolUse(string name, object input) => JsonSerializer.Serialize(new
    {
        type = "assistant",
        message = new { content = new object[] { new { type = "tool_use", name, input } } },
    });

    [Fact]
    public void Last_step_is_the_chats_wording_of_the_last_tool_call_in_the_tail()
    {
        var read = ToolUse("Read", new { file_path = Path.Combine(_project.Root, "src", "a.cs") });
        var bash = ToolUse("Bash", new { command = "dotnet build" });
        var tail = new[]
        {
            "=== attempt 1/3 — 2026-12-09T13:46:10 ===", read, bash,
            "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"done\"}]}}",
            "{\"type\":\"user\"}",
        };

        Assert.Equal(new ChatFrames(_project.Root).Read(bash).Step, EvidenceReader.LastStep(tail, _project.Root));
        Assert.Equal("Running dotnet build", EvidenceReader.LastStep(tail, _project.Root));
        Assert.Equal("Reading src/a.cs", EvidenceReader.LastStep(tail[..2], _project.Root));
        Assert.Equal(new ChatFrames(_project.Root).Read(read).Step, ChatFrames.StepOf(read, _project.Root));
        Assert.Null(EvidenceReader.LastStep(tail[3..], _project.Root));
    }

    // ---- API ----

    [Fact]
    public async Task Lane_and_detail_carry_the_run_state_of_a_running_command()
    {
        _project.WriteCmd(Id, status: "running");
        _project.WriteCmd("0006-next", status: "ready");
        var log = _project.WriteEvidence(Id, "claude.log",
            $"=== plan — {_clock.UtcNow.AddMinutes(-10).LocalDateTime:yyyy-MM-ddTHH:mm:ss} ===\n{ToolUse("Bash", new { command = "dotnet test" })}\n");
        File.SetLastWriteTimeUtc(log, _clock.UtcNow.AddMinutes(-9).UtcDateTime);
        WriteState(phase: "agent");
        _probe.Processes[Pid] = Started;
        using var factory = Factory();
        using var client = factory.CreateClient();

        var lane = await client.GetFromJsonAsync<JsonElement>("/api/projects/proj/commands");
        Assert.Equal("live", lane[0].GetProperty("runState").GetString());
        Assert.Equal(600, lane[0].GetProperty("durationSeconds").GetInt32());
        Assert.Equal(JsonValueKind.Null, lane[1].GetProperty("runState").ValueKind);

        var run = (await client.GetFromJsonAsync<JsonElement>($"/api/projects/proj/commands/{Id}")).GetProperty("run");
        Assert.Equal("live", run.GetProperty("state").GetString());
        Assert.Equal(Pid, run.GetProperty("pid").GetInt32());
        Assert.Equal("agent", run.GetProperty("phase").GetString());
        Assert.Equal((1, 3), (run.GetProperty("attempt").GetInt32(), run.GetProperty("maxAttempts").GetInt32()));
        Assert.Equal(_clock.UtcNow.AddMinutes(-9), run.GetProperty("lastOutput").GetDateTimeOffset());
        Assert.Equal("Running dotnet test", run.GetProperty("lastStep").GetString());

        // The worker is gone: the same files now read as interrupted, and the duration stops.
        _probe.Processes.Clear();
        lane = await client.GetFromJsonAsync<JsonElement>("/api/projects/proj/commands");
        Assert.Equal("interrupted", lane[0].GetProperty("runState").GetString());
        Assert.Equal(60, lane[0].GetProperty("durationSeconds").GetInt32());
        run = (await client.GetFromJsonAsync<JsonElement>($"/api/projects/proj/commands/{Id}")).GetProperty("run");
        Assert.Equal("interrupted", run.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("lastStep").ValueKind);

        var notRunning = await client.GetFromJsonAsync<JsonElement>("/api/projects/proj/commands/0006-next");
        Assert.Equal(JsonValueKind.Null, notRunning.GetProperty("run").ValueKind);
    }

    [Fact]
    public async Task Last_step_only_in_the_plan_and_agent_phases()
    {
        _project.WriteCmd(Id, status: "running");
        _project.WriteEvidence(Id, "claude.log", ToolUse("Bash", new { command = "dotnet test" }) + "\n");
        WriteState(phase: "build");
        _probe.Processes[Pid] = Started;
        using var factory = Factory();
        using var client = factory.CreateClient();

        var run = (await client.GetFromJsonAsync<JsonElement>($"/api/projects/proj/commands/{Id}")).GetProperty("run");

        Assert.Equal(JsonValueKind.Null, run.GetProperty("lastStep").ValueKind);
    }

    [Fact]
    public async Task Recover_answers_409_without_spawning_unless_the_run_is_interrupted()
    {
        _project.WriteCmd(Id, status: "running");
        _project.WriteCmd("0006-by-hand", status: "running");
        _project.WriteCmd("0007-done", status: "done");
        _project.WriteEvidence("0007-done", "state.yml", $"pid: {Pid}\nstarted: 2026-12-09T12:46:10Z\n");
        WriteState();
        _probe.Processes[Pid] = Started; // a live worker
        using var factory = Factory();
        using var client = factory.CreateClient();

        foreach (var id in new[] { Id, "0006-by-hand", "0007-done" })
        {
            var response = await client.PostAsync($"/api/projects/proj/commands/{id}/recover", content: null);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.False(string.IsNullOrEmpty((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/projects/proj/commands/9999-nope/recover", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/projects/nope/commands/{Id}/recover", null)).StatusCode);

        Assert.Empty(_runner.Calls);
        Assert.False(File.Exists(MfWatchWakeFile.PathFor(_project.Root)));
    }

    [Fact]
    public async Task Recover_spawns_the_configured_worker_and_wakes_the_watcher_on_exit_0()
    {
        _project.WriteCmd(Id, status: "running");
        WriteState();
        _runner.Results.Enqueue(new ProcessResult(0, $"[{Id}] interrupted run set back to ready (attempt 1/3 used)\n", "", false));
        using var factory = Factory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync($"/api/projects/proj/commands/{Id}/recover", content: null);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("exitCode").GetInt32());
        Assert.Contains("set back to ready", body.GetProperty("output").GetString());
        Assert.False(body.GetProperty("dirtyTree").GetBoolean());
        var call = Assert.Single(_runner.Calls);
        Assert.Equal("my-worker", call.Executable);
        Assert.Equal(new[] { "recover", "--project", _project.Root, Id }, call.Arguments);
        Assert.Equal(_project.Root, Assert.Single(_runner.WorkingDirectories));
        Assert.True(File.Exists(MfWatchWakeFile.PathFor(_project.Root)));
        // The cockpit wrote no status itself: that is the worker's commit.
        Assert.Contains("status: running", File.ReadAllText(_project.CmdPath(Id)));
    }

    [Fact]
    public async Task Recover_shows_a_refusal_and_does_not_wake_on_exit_3()
    {
        _project.WriteCmd(Id, status: "running");
        WriteState();
        _runner.Results.Enqueue(new ProcessResult(3, "refused: the working tree has changes (4 paths)\n", "", false));
        using var factory = Factory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync($"/api/projects/proj/commands/{Id}/recover", content: null);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, body.GetProperty("exitCode").GetInt32());
        Assert.Equal("refused: the working tree has changes (4 paths)", body.GetProperty("output").GetString());
        Assert.True(body.GetProperty("dirtyTree").GetBoolean());
        Assert.False(File.Exists(MfWatchWakeFile.PathFor(_project.Root)));
    }

    [Fact]
    public async Task Config_shows_the_worker_command()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        var config = await client.GetFromJsonAsync<JsonElement>("/api/config");

        Assert.Equal("my-worker", config.GetProperty("workerCommand").GetString());
    }
}

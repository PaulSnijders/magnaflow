using System.Net;
using System.Text.Json;
using MagnaFlow.MfCockpit.Release;
using MagnaFlow.MfCockpit.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>GET /api/projects/{name}/release (docs/specs/concepts/release.md#endpoint), read as raw
/// JSON: the field names are the contract a project's own app reads.</summary>
public class ReleaseApiIntegrationTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly string _configPath;
    private readonly FakeWatchControl _watchControl = new() { RunningResult = true };
    private readonly FakeHealthProbe _probe = new();

    private sealed class FakeHealthProbe : IHealthProbe
    {
        public List<string> Probed { get; } = [];

        public Task<HealthResult> ProbeAsync(string baseUrl, CancellationToken cancellationToken = default)
        {
            lock (Probed) Probed.Add(baseUrl);
            return Task.FromResult(baseUrl.EndsWith("7311", StringComparison.Ordinal)
                ? new HealthResult(false, null, "refused", null)
                : new HealthResult(true, 200, null, JsonDocument.Parse("""{"commit":"3f2a9c1e00","schemaVersion":"7"}""").RootElement.Clone()));
        }
    }

    public ReleaseApiIntegrationTests()
    {
        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        CockpitFactory.WriteConfig(_configPath, ("proj", _project.Root));
        _project.WriteFile(".magnaflow/actions.yml", """
            actions:
              prepare:
                script: scripts/prepare
              go-live:
                script: scripts/go-live
            """);
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private const string Release = """
        release:
          environments:
            - name: test
              label: Test
              url: http://localhost:7310
            - name: prod-next
              label: Next version
              url: http://localhost:7313
            - name: prod
              label: Production
              url: http://localhost:7311
            - name: broken
              label: Broken
          steps:
            - action: prepare
              label: Prepare
              from: test
              to: prod-next
            - action: go-live
              label: Go live
              from: prod-next
              to: prod
            - action: missing
              label: Nope
              from: prod
              to: broken
        """;

    private CockpitFactory Factory() => new(_configPath, services =>
    {
        services.AddSingleton<IWatchControl>(_watchControl);
        services.AddSingleton<IHealthProbe>(_probe);
    });

    private async Task<JsonElement> GetRelease()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/projects/proj/release");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task An_unknown_project_is_404()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/projects/nope/release")).StatusCode);
    }

    [Fact]
    public async Task Without_a_release_section_it_is_only_configured_false_and_probes_nothing()
    {
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: make\n");

        var json = await GetRelease();

        Assert.Equal("""{"configured":false}""", json.GetRawText());
        Assert.Empty(_probe.Probed);
    }

    [Fact]
    public async Task The_chain_with_health_and_step_state()
    {
        _project.WriteFile(".magnaflow/config.yml", Release);
        _project.WriteFile(".magnaflow/actions/prepare.last.yml",
            "run_at: 2026-12-14T10:02:11+01:00\ntrigger: manual\nresult: ok\nduration_seconds: 42\n");
        _project.WriteFile(".magnaflow/actions/prepare.log",
            "=== action prepare (manual) — 2026-12-14T10:01:29 ===\n[12s] migrated\n=== result: ok — 42s ===\n");

        var json = await GetRelease();

        Assert.True(json.GetProperty("configured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("error").ValueKind);
        Assert.True(json.GetProperty("watcher").GetBoolean());
        Assert.False(json.GetProperty("busy").GetBoolean());

        var envs = json.GetProperty("environments");
        Assert.Equal(4, envs.GetArrayLength());
        var test = envs[0];
        Assert.Equal("http://localhost:7310", test.GetProperty("link").GetString());
        Assert.True(test.GetProperty("health").GetProperty("reachable").GetBoolean());
        Assert.Equal(200, test.GetProperty("health").GetProperty("status").GetInt32());
        Assert.Equal("3f2a9c1e00", test.GetProperty("health").GetProperty("body").GetProperty("commit").GetString());
        var prod = envs[2].GetProperty("health");
        Assert.Equal(("refused", JsonValueKind.Null, JsonValueKind.Null),
            (prod.GetProperty("reason").GetString(), prod.GetProperty("status").ValueKind, prod.GetProperty("body").ValueKind));
        Assert.Equal("url is missing", envs[3].GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, envs[3].GetProperty("health").ValueKind);
        Assert.Equal(3, _probe.Probed.Count); // the invalid one is not probed

        var steps = json.GetProperty("steps");
        var prepare = steps[0];
        Assert.Equal("Prepare: Test → Next version?", prepare.GetProperty("confirm").GetString());
        Assert.False(prepare.GetProperty("pending").GetBoolean());
        Assert.Equal("[12s] migrated", prepare.GetProperty("lastLine").GetString());
        var last = prepare.GetProperty("last");
        Assert.Equal(("2026-12-14T10:02:11+01:00", "manual", "ok", 42),
            (last.GetProperty("runAt").GetString(), last.GetProperty("trigger").GetString(),
             last.GetProperty("result").GetString(), last.GetProperty("durationSeconds").GetInt32()));
        Assert.Equal(JsonValueKind.Null, steps[1].GetProperty("last").ValueKind); // never ran
        Assert.Equal(JsonValueKind.Null, steps[1].GetProperty("lastLine").ValueKind);
        Assert.Contains("is not an action", steps[2].GetProperty("error").GetString());
    }

    [Fact]
    public async Task One_request_file_makes_it_busy_and_the_step_pending()
    {
        _project.WriteFile(".magnaflow/config.yml", Release);
        _project.WriteFile(".magnaflow/actions/go-live.request", "");
        _watchControl.RunningResult = false;

        var json = await GetRelease();

        Assert.True(json.GetProperty("busy").GetBoolean());
        Assert.False(json.GetProperty("watcher").GetBoolean());
        Assert.False(json.GetProperty("steps")[0].GetProperty("pending").GetBoolean());
        Assert.True(json.GetProperty("steps")[1].GetProperty("pending").GetBoolean());
    }

    [Fact]
    public async Task A_section_error_has_empty_lists()
    {
        _project.WriteFile(".magnaflow/config.yml", "release:\n  environments: nope\n");

        var json = await GetRelease();

        Assert.True(json.GetProperty("configured").GetBoolean());
        Assert.Equal("release.environments must be a list", json.GetProperty("error").GetString());
        Assert.Equal(0, json.GetProperty("environments").GetArrayLength());
        Assert.Equal(0, json.GetProperty("steps").GetArrayLength());
    }
}

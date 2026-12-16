using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The index page's spec kit card API (docs/specs/cockpit/index.md#kit).</summary>
public class KitApiIntegrationTests : IDisposable
{
    private readonly TempProject _kit = new();
    private readonly TempProject _full = new();      // stamp + action, watcher runs
    private readonly TempProject _stampOnly = new(); // stamp, no action
    private readonly TempProject _plain = new();     // neither
    private readonly TempProject _noWatcher = new(); // action, watcher not running
    private readonly string _missing = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N"));
    private readonly string _configPath;
    private readonly PerProjectWatchControl _watchControl = new();

    private const string KitUpdateAction = """
        actions:
          kit-update:
            description: Update the spec kit
            prompt: Update the spec kit.
        """;

    public KitApiIntegrationTests()
    {
        _kit.WriteFile("KIT.md", "# spec-kit — version 1.10\n");

        _full.WriteFile("docs/specs/README.md", "# Specs\n\n<!-- spec-kit version: 1.9 — do not edit -->\n");
        _full.WriteFile(".magnaflow/actions.yml", KitUpdateAction);
        _full.WriteFile(".magnaflow/actions/kit-update.last.yml", "run_at: 2026-12-01T09:00:00+01:00\ntrigger: manual\nresult: \"ok\"\nduration_seconds: 30\n");
        _full.WriteFile(".magnaflow/mf-watch.lock", "123\n");
        _watchControl.Running.Add(_full.Root);

        _stampOnly.WriteFile("docs/specs/README.md", "<!-- mf-spec kit version: 1.10 -->\n");

        _plain.WriteFile("docs/specs/README.md", "# Specs\n");

        _noWatcher.WriteFile(".magnaflow/actions.yml", KitUpdateAction);

        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        CockpitFactory.WriteConfigWithNewProject(_configPath, new CockpitFactory.NewProjectSpec(null, _kit.Root, null),
            ("full", _full.Root), ("stamp", _stampOnly.Root), ("plain", _plain.Root), ("nowatch", _noWatcher.Root), ("gone", _missing));
    }

    public void Dispose()
    {
        foreach (var p in new[] { _kit, _full, _stampOnly, _plain, _noWatcher })
            p.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private CockpitFactory Factory() => new(_configPath, services =>
    {
        services.AddSingleton<IWatchControl>(_watchControl);
        services.AddSingleton<IGitClient>(new FakeGitClient());
    });

    private static string Request(TempProject p) => Path.Combine(p.MagnaflowDir, "actions", "kit-update.request");

    [Fact]
    public async Task Get_lists_projects_with_a_stamp_or_the_action_in_registry_order()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        var dto = await client.GetFromJsonAsync<KitDto>("/api/kit");

        Assert.Equal("1.10", dto!.Latest);
        Assert.Equal(["full", "stamp", "nowatch"], dto.Projects.Select(p => p.Name));

        var full = dto.Projects[0];
        Assert.Equal(("1.9", true, true, true, false), (full.Version, full.Behind, full.Action, full.Watcher, full.Pending));
        Assert.Equal("ok", full.Last!.Result);

        var stamp = dto.Projects[1];
        Assert.Equal(("1.10", false, false, false, false), (stamp.Version, stamp.Behind, stamp.Action, stamp.Watcher, stamp.Pending));
        Assert.Null(stamp.Last);

        var nowatch = dto.Projects[2];
        Assert.Equal((null, false, true, false), (nowatch.Version, nowatch.Behind, nowatch.Action, nowatch.Watcher));
    }

    [Fact]
    public async Task Get_names_the_last_run_run_at_and_shows_a_pending_request()
    {
        _full.WriteFile(".magnaflow/actions/kit-update.request", "");
        using var factory = Factory();
        using var client = factory.CreateClient();

        var json = await client.GetStringAsync("/api/kit");
        using var doc = JsonDocument.Parse(json);
        var full = doc.RootElement.GetProperty("projects")[0];

        Assert.True(full.GetProperty("pending").GetBoolean());
        Assert.Equal("2026-12-01T09:00:00+01:00", full.GetProperty("last").GetProperty("run_at").GetString());
    }

    [Fact]
    public async Task Get_without_a_kit_setting_has_no_latest_and_nothing_behind()
    {
        CockpitFactory.WriteConfig(_configPath, ("full", _full.Root));
        using var factory = Factory();
        using var client = factory.CreateClient();

        var dto = await client.GetFromJsonAsync<KitDto>("/api/kit");

        Assert.Null(dto!.Latest);
        Assert.False(dto.Projects.Single().Behind);
    }

    [Fact]
    public async Task Post_requests_where_it_can_and_skips_the_rest_with_the_reason()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/kit/update", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<KitUpdateDto>();
        Assert.Equal(["full"], dto!.Requested);
        Assert.Equal(
            [("stamp", "no kit-update action"), ("plain", "no kit-update action"), ("nowatch", "no watcher runs"), ("gone", "path missing")],
            dto.Skipped.Select(s => (s.Name, s.Reason)));
        Assert.True(File.Exists(Request(_full)));
        Assert.True(File.Exists(MfWatchWakeFile.PathFor(_full.Root)));
        Assert.False(File.Exists(Request(_noWatcher)));
        Assert.False(Directory.Exists(_missing));
    }

    [Fact]
    public async Task Post_skips_a_project_already_queued_and_still_requests_the_others()
    {
        _watchControl.Running.Add(_noWatcher.Root);
        _full.WriteFile(".magnaflow/actions/kit-update.request", "");
        using var factory = Factory();
        using var client = factory.CreateClient();

        var dto = await (await client.PostAsync("/api/kit/update", null)).Content.ReadFromJsonAsync<KitUpdateDto>();

        Assert.Equal(["nowatch"], dto!.Requested);
        Assert.Contains(dto.Skipped, s => s is { Name: "full", Reason: "already queued" });
        Assert.True(File.Exists(Request(_noWatcher)));
        Assert.True(File.Exists(MfWatchWakeFile.PathFor(_noWatcher.Root)));
    }

    /// <summary>A watcher per project: the shared fake answers one value for every project.</summary>
    private sealed class PerProjectWatchControl : IWatchControl
    {
        public HashSet<string> Running { get; } = [];

        public Task<bool> IsRunningAsync(string projectRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(Running.Contains(projectRoot));

        public Task<WatchControlResult> StartAsync(string projectRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WatchControlResult(true, null));

        public Task<WatchControlResult> StopAsync(string projectRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WatchControlResult(true, null));
    }
}

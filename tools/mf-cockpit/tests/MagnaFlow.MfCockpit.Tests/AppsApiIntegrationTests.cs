using System.Net;
using System.Text.Json;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>GET /api/projects/{name}/apps/{key} (docs/specs/concepts/machine-config.md#apps): every row of
/// the status table, read as raw JSON — the body is the contract an app reads.</summary>
public class AppsApiIntegrationTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly string _configPath;

    public AppsApiIntegrationTests()
    {
        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        CockpitFactory.WriteConfig(_configPath, ("proj", _project.Root));
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private const string Apps = """
        build:
          command: make
        apps:
          thething:
            grens: standaard
            bells: { Beoordelen: gate-pm, Plan: gate-plan }
            gates: { pm: true, tech: false }
            max: 3
            label: "true"
          other:
            secret_looking: nope
        """;

    private async Task<(HttpStatusCode Status, string Body)> Get(string path)
    {
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();
        var response = await client.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Error(string body) => JsonDocument.Parse(body).RootElement.GetProperty("error").GetString()!;

    [Fact]
    public async Task An_unknown_project_is_a_bare_404()
    {
        var (status, body) = await Get("/api/projects/nope/apps/thething");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("", body);
    }

    [Theory]
    [InlineData("Thing")]
    [InlineData("-x")]
    [InlineData("a_b")]
    public async Task A_key_outside_the_pattern_is_400(string key)
    {
        _project.WriteFile(".magnaflow/config.yml", Apps);

        var (status, body) = await Get($"/api/projects/proj/apps/{key}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(key, Error(body));
    }

    [Theory]
    [InlineData(null)]                                            // no config.yml
    [InlineData("")]                                              // an empty file
    [InlineData("# only a comment\n")]
    [InlineData("build:\n  command: make\n")]                     // no apps
    [InlineData("apps:\n")]                                       // apps with no value
    [InlineData("apps: ~\n")]
    [InlineData("apps: {}\n")]
    [InlineData("apps:\n  other:\n    a: 1\n")]                   // no apps.thething
    [InlineData("apps:\n  thething:\n")]                          // apps.thething with no value
    [InlineData("apps:\n  thething: null\n")]
    public async Task Absent_or_empty_is_404_naming_the_key(string? content)
    {
        if (content is not null)
            _project.WriteFile(".magnaflow/config.yml", content);

        var (status, body) = await Get("/api/projects/proj/apps/thething");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("no apps.thething", Error(body));
    }

    [Theory]
    [InlineData("apps: [unclosed\n", "not valid YAML")]
    [InlineData("a: 1\na: 2\n", "not valid YAML")]
    [InlineData("- a\n- b\n", "config.yml is not a mapping")]
    [InlineData("apps: [a]\n", "apps is not a mapping")]
    [InlineData("apps: { thething: 3 }\n", "apps.thething is not a mapping")]
    [InlineData("apps:\n  thething: \"\"\n", "apps.thething is not a mapping")]
    [InlineData("apps:\n  thething:\n    ? [a, b]\n    : 1\n", "not a scalar")]
    public async Task Broken_yaml_or_a_wrong_shape_is_422(string content, string expected)
    {
        _project.WriteFile(".magnaflow/config.yml", content);

        var (status, body) = await Get("/api/projects/proj/apps/thething");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains(expected, Error(body));
    }

    [Fact]
    public async Task The_section_comes_back_as_json_and_other_keys_never_do()
    {
        _project.WriteFile(".magnaflow/config.yml", Apps);

        var (status, body) = await Get("/api/projects/proj/apps/thething");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            """{"grens":"standaard","bells":{"Beoordelen":"gate-pm","Plan":"gate-plan"},"gates":{"pm":true,"tech":false},"max":3,"label":"true"}""",
            body);
        Assert.DoesNotContain("secret_looking", body);
        Assert.DoesNotContain("make", body);
    }

    [Fact]
    public async Task The_file_is_read_fresh_on_every_request()
    {
        _project.WriteFile(".magnaflow/config.yml", "apps:\n  thething:\n    v: 1\n");
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var first = await client.GetStringAsync("/api/projects/proj/apps/thething");
        _project.WriteFile(".magnaflow/config.yml", "apps:\n  thething:\n    v: 2\n");
        var second = await client.GetStringAsync("/api/projects/proj/apps/thething");

        Assert.Equal("""{"v":1}""", first);
        Assert.Equal("""{"v":2}""", second);
    }
}

using System.Text.RegularExpressions;
using MagnaFlow.MfCockpit.Config;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>
/// GET /api/projects/{name}/apps/{key} (docs/specs/concepts/machine-config.md#apps): one
/// `apps.&lt;key&gt;` of the project's `.magnaflow/config.yml`, passed through as JSON for an app that
/// serves the project. The cockpit never interprets it beyond "is a mapping". The file is read fresh
/// on every request; nothing is cached. There is no write endpoint.
/// </summary>
public static partial class AppsEndpoints
{
    public static void MapAppsApi(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/projects/{name}/apps/{key}", (string name, string key, ProjectRegistry registry) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();

            if (!KeyPattern().IsMatch(key))
                return Results.BadRequest(new { error = $"invalid app key '{key}': use [a-z0-9][a-z0-9-]*" });

            var result = Read(ProjectConfigReader.ConfigPath(project.Path), key);
            return result.Status switch
            {
                StatusCodes.Status200OK => Results.Text(result.Json!, "application/json"),
                var status => Results.Json(new { error = result.Error }, statusCode: status),
            };
        });
    }

    /// <summary>The outcome of reading one `apps.&lt;key&gt;`: 200 with the JSON text, or 404/422 with a short error.</summary>
    public sealed record AppsResult(int Status, string? Json, string? Error);

    public static AppsResult Read(string configPath, string key)
    {
        var notFound = new AppsResult(StatusCodes.Status404NotFound, null, $"no apps.{key}");
        if (!File.Exists(configPath))
            return notFound;

        var yaml = new YamlStream();
        try
        {
            using var reader = new StringReader(File.ReadAllText(configPath));
            yaml.Load(reader);
        }
        catch (YamlException ex)
        {
            return Unprocessable($"config.yml is not valid YAML (line {ex.Start.Line}, column {ex.Start.Column})");
        }
        catch (ArgumentException)
        {
            // A duplicate mapping key, as YamlDotNet's representation model reports it.
            return Unprocessable("config.yml is not valid YAML (duplicate key)");
        }

        if (yaml.Documents.Count == 0 || IsNull(yaml.Documents[0].RootNode))
            return notFound;
        if (yaml.Documents[0].RootNode is not YamlMappingNode root)
            return Unprocessable("config.yml is not a mapping");

        var apps = Child(root, "apps");
        if (apps is null || IsNull(apps))
            return notFound;
        if (apps is not YamlMappingNode appsMap)
            return Unprocessable("apps is not a mapping");

        var section = Child(appsMap, key);
        if (section is null || IsNull(section))
            return notFound;
        if (section is not YamlMappingNode)
            return Unprocessable($"apps.{key} is not a mapping");

        try
        {
            return new AppsResult(StatusCodes.Status200OK, YamlToJson.Convert(section, $"apps.{key}")!.ToJsonString(), null);
        }
        catch (YamlToJsonException ex)
        {
            return Unprocessable(ex.Message);
        }
    }

    private static AppsResult Unprocessable(string error) => new(StatusCodes.Status422UnprocessableEntity, null, error);

    /// <summary>A plain empty / `~` / `null` scalar: "no value", which the spec treats as absent.</summary>
    private static bool IsNull(YamlNode node) =>
        node is YamlScalarNode s && s.Style == ScalarStyle.Plain && YamlToJson.ConvertScalar(s) is null;

    private static YamlNode? Child(YamlMappingNode map, string key)
    {
        foreach (var (k, v) in map.Children)
            if (k is YamlScalarNode s && s.Value == key)
                return v;
        return null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex KeyPattern();
}

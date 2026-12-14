using System.Security.Cryptography;
using System.Text;
using MagnaFlow.MfCockpit.Agents;
using MagnaFlow.MfCockpit.Models;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MagnaFlow.MfCockpit.Config;

/// <summary>
/// Read-only parsing of the target project's own .magnaflow/config.yml (ontwerp-v0.3.md "The
/// Config page") for the summary card, the run-status "configured?" check, and the PUT save flow's
/// validation. Own implementation, not a reference to MagnaFlow.WorkerController.Config.
/// ProjectConfig — same decoupling every tool in this repo keeps (no library coupling, ontwerp-
/// v0.1.md "Tech"). Tolerant everywhere except Validate(): a file that's already broken on disk
/// still needs to display *something* in the summary card and the run-status check.
/// </summary>
public static class ProjectConfigReader
{
    private static readonly string[] KnownTopLevelKeys = ["build", "test", "defaults", "agent", "run", "hooks", "release", "apps"];

    public static string ConfigPath(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "config.yml");

    public static string ComputeHash(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    public static ProjectConfigSummaryDto Summarize(string content)
    {
        var dto = TryDeserialize(content) ?? new ConfigDto();
        return new ProjectConfigSummaryDto(
            ResolveCommands(dto.Build),
            ResolveCommands(dto.Test),
            dto.Defaults?.MaxAttempts ?? 3,
            ServiceNames(dto) ?? []);
    }

    /// <summary>Null when the project has no `run:` block at all — including when the file fails to
    /// parse — ontwerp-v0.3.md's "configured: false" shape: the run card/chip simply doesn't appear
    /// rather than surfacing a YAML error in a place meant for process status. A `run:` block
    /// present with an empty (or absent) `services:` list is still "configured" (non-null, possibly
    /// empty) — the card ends up hidden anyway on an empty list, same visual outcome.</summary>
    public static IReadOnlyList<string>? ReadRunServiceNames(string content)
    {
        var dto = TryDeserialize(content);
        return dto is null ? null : ServiceNames(dto);
    }

    /// <summary>Whether the project opts into mf-run's stable instance (`run.stable`) — presence
    /// only, its shape is mf-run's concern. False for a file that fails to parse.</summary>
    public static bool HasRunStable(string content) => TryDeserialize(content)?.Run?.Stable is not null;

    /// <summary>`agent.profiles` of the project's config.yml (docs/specs/concepts/agent-profiles.md),
    /// validated by the cockpit's own copy of AgentProfiles. Profiles holds the valid ones, Invalid
    /// the problems of the others. ChatWritten: a `chat` profile is written, valid or not (also true
    /// when the section is not a mapping at all), so the chat must not run without it. A missing
    /// file or one that does not parse has no profiles.</summary>
    public sealed record AgentProfilesRead(IReadOnlyList<AgentProfile> Profiles, IReadOnlyList<string> Invalid, bool ChatWritten);

    public static AgentProfilesRead ReadAgentProfiles(string projectRoot)
    {
        object? raw = null;
        try
        {
            var path = ConfigPath(projectRoot);
            if (File.Exists(path))
                raw = TryDeserialize(File.ReadAllText(path))?.Agent?.Profiles;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable: the same as no file.
        }
        var invalid = new List<string>();
        var profiles = AgentProfiles.Parse(raw, projectRoot, invalid);
        var chatWritten = raw is not null
            && (raw is not IDictionary<object, object> map || map.Keys.Any(k => k?.ToString() == "chat"));
        return new AgentProfilesRead(profiles, invalid, chatWritten);
    }

    /// <summary>PUT's own gate (ontwerp-v0.3.md "Save flow"): a real YAML syntax error is a
    /// rejection (400, with position info for display); an unrecognized top-level key is only ever
    /// a warning — config.yml is shared by tools with different vocabularies, the cockpit must not
    /// become the schema police for all of them.</summary>
    public static (IReadOnlyList<string> Warnings, string? ParseError) Validate(string content)
    {
        Dictionary<string, object?> raw;
        try
        {
            raw = new DeserializerBuilder().Build().Deserialize<Dictionary<string, object?>>(content)
                  ?? new Dictionary<string, object?>();
        }
        catch (YamlException ex)
        {
            return ([], $"line {ex.Start.Line}, column {ex.Start.Column}: {ex.Message}");
        }

        var unknown = raw.Keys.Where(k => !KnownTopLevelKeys.Contains(k, StringComparer.Ordinal)).ToList();
        IReadOnlyList<string> warnings = unknown.Count > 0
            ? [$"unrecognized top-level key(s): {string.Join(", ", unknown)}"]
            : [];
        return (warnings, null);
    }

    private static ConfigDto? TryDeserialize(string content)
    {
        try { return Deserializer().Deserialize<ConfigDto>(content); }
        catch (YamlException) { return null; }
    }

    private static IReadOnlyList<string>? ServiceNames(ConfigDto dto)
    {
        if (dto.Run is null)
            return null;
        var services = dto.Run.Services ?? [];
        return services.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToList();
    }

    private static IReadOnlyList<string> ResolveCommands(CommandDto? dto)
    {
        if (!string.IsNullOrWhiteSpace(dto?.Command))
            return [dto.Command.Trim()];
        if (dto?.Commands is { Count: > 0 })
            return dto.Commands.Select(DescribeEntry).Where(c => c.Length > 0).ToList();
        return [];
    }

    /// <summary>A `commands:` entry is a string or a `{run, paths}` mapping (path-scoped, the
    /// worker runs it only when a cmd touched those paths) — shown as "run (paths: a/, b)".
    /// Tolerant: validating the entry is the worker's job.</summary>
    private static string DescribeEntry(object? entry)
    {
        if (entry is string s)
            return s.Trim();
        if (entry is not IDictionary<object, object> map)
            return "";
        var run = map.TryGetValue("run", out var r) ? r?.ToString()?.Trim() ?? "" : "";
        var paths = map.TryGetValue("paths", out var p) && p is IEnumerable<object> list
            ? string.Join(", ", list.Select(x => x?.ToString()?.Trim()).Where(x => !string.IsNullOrEmpty(x)))
            : "";
        return paths.Length > 0 ? $"{run} (paths: {paths})" : run;
    }

    private static IDeserializer Deserializer() =>
        new DeserializerBuilder().WithNamingConvention(UnderscoredNamingConvention.Instance).IgnoreUnmatchedProperties().Build();

    private sealed class ConfigDto
    {
        public CommandDto? Build { get; set; }
        public CommandDto? Test { get; set; }
        public DefaultsDto? Defaults { get; set; }
        public AgentSectionDto? Agent { get; set; }
        public RunSectionDto? Run { get; set; }
    }

    private sealed class AgentSectionDto
    {
        /// <summary>Untyped: AgentProfiles.Parse validates it key by key.</summary>
        public object? Profiles { get; set; }
    }

    private sealed class CommandDto
    {
        public string? Command { get; set; }
        /// <summary>Strings or mappings (YamlDotNet gives a dictionary for the latter).</summary>
        public List<object>? Commands { get; set; }
    }

    private sealed class DefaultsDto
    {
        public int? MaxAttempts { get; set; }
    }

    private sealed class RunSectionDto
    {
        public List<ServiceNameDto>? Services { get; set; }
        public object? Stable { get; set; }
    }

    private sealed class ServiceNameDto
    {
        public string? Name { get; set; }
    }
}

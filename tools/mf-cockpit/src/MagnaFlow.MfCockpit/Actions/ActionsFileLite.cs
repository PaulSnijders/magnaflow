using System.Globalization;
using System.Text.RegularExpressions;
using MagnaFlow.MfCockpit.Config;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MagnaFlow.MfCockpit.Actions;

/// <summary>One action as the Actions card shows it. Schedule is display text: `every N min`,
/// `daily HH:mm`, `cron &lt;expr&gt;` or `manual`, followed by ` · if &lt;condition&gt;` when the action
/// has one, ` · profile &lt;name&gt;` when it runs under an agent profile and ` · no tree` for `tree: none`. An invalid action has its problems in Error (joined by "; ") and an empty Kind and
/// Schedule.</summary>
public sealed record ActionLite(string Name, string? Description, string Kind, string Schedule, string? Error = null);

/// <summary>`.magnaflow/actions/&lt;name&gt;.last.yml` as written by mf-worker: the last run, plus a
/// refusal and a condition skip newer than that run. Times are passed through as written.</summary>
public sealed record ActionLastLite(string? RunAt, string? Trigger, string? Result, int? DurationSeconds, string? RefusedAt, string? Refused,
    string? SkippedAt, string? Skipped);

/// <summary>
/// The cockpit's reader of .magnaflow/actions.yml (docs/specs/concepts/actions.md "The file"):
/// the same validation as mf-worker's ActionsFile, so an invalid action's row shows the same
/// problems the worker would give for that name. Duplicated rather than referenced, like every other file format the cockpit reads.
/// Names are what the Run endpoint turns into file paths: only the name of a valid action in a
/// parsed file is ever used for one, and the pattern keeps it to one plain path segment.
/// </summary>
public static class ActionsFileLite
{
    private static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);

    public static string FilePath(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "actions.yml");

    public static string Directory(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "actions");

    public static string RequestPath(string projectRoot, string name) => Path.Combine(Directory(projectRoot), $"{name}.request");

    public static string LogPath(string projectRoot, string name) => Path.Combine(Directory(projectRoot), $"{name}.log");

    /// <summary>A run is requested and not yet over: mf-watch deletes the request file only when the
    /// run has ended, so this covers waiting and running.</summary>
    public static bool IsPending(string projectRoot, string name) => File.Exists(RequestPath(projectRoot, name));

    /// <summary>Null actions with a null error: no file. Null actions with an error: it does not parse.
    /// Otherwise every action in file order, an invalid one with its Error set: validation is per action.</summary>
    public static (IReadOnlyList<ActionLite>? Actions, string? Error) Load(string projectRoot)
    {
        var path = FilePath(projectRoot);
        if (!File.Exists(path))
            return (null, null);

        Dictionary<string, ActionDto?>? actions;
        try
        {
            actions = Deserializer().Deserialize<FileDto>(File.ReadAllText(path))?.Actions;
        }
        catch (Exception ex)
        {
            return (null, $"invalid YAML: {ex.Message}");
        }
        if (actions is null)
            return (null, "no 'actions:' section");

        // Read once, and only when an action names a profile.
        Dictionary<string, bool>? profileReadOnly = null;

        var result = new List<ActionLite>();
        foreach (var (name, a) in actions)
        {
            var problems = new List<string>();
            void Problem(string field, string message) => problems.Add($"{field} {message}");

            if (!NamePattern.IsMatch(name))
                Problem("name", "must match [a-z0-9][a-z0-9-]*");
            var hasScript = !string.IsNullOrWhiteSpace(a?.Script);
            var hasPrompt = !string.IsNullOrWhiteSpace(a?.Prompt);
            if (hasScript == hasPrompt)
                Problem("script/prompt", hasScript ? "are both set (set exactly one)" : "is missing (set exactly one)");
            var schedules = new List<string>();
            if (a?.EveryMinutes is not null) schedules.Add("every_minutes");
            if (a?.At is not null) schedules.Add("at");
            if (a?.Cron is not null) schedules.Add("cron");
            if (schedules.Count > 1)
                Problem("schedule", $"sets {string.Join(", ", schedules)}; set at most one of every_minutes, at and cron");
            if (a?.EveryMinutes is <= 0)
                Problem("every_minutes", "must be a positive integer");
            if (a?.At is not null && !TimeOnly.TryParseExact(a.At.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                Problem("at", $"'{a.At}' is not a time as HH:mm");
            if (a?.Cron is not null && !CronExpression.TryParse(a.Cron, out _, out var cronError))
                Problem("cron", $"'{a.Cron}': {cronError}");
            if (a?.TimeoutMinutes is <= 0)
                Problem("timeout_minutes", "must be a positive integer");
            if (a?.Condition is not null && string.IsNullOrWhiteSpace(a.Condition))
                Problem("condition", "must name a script");
            if (a?.ConditionArgs is not null && a.Condition is null)
                Problem("condition_args", "needs condition");
            if (!string.IsNullOrWhiteSpace(a?.Condition) && schedules.Count == 0)
                Problem("condition", "needs every_minutes, at or cron (only a scheduled run evaluates it)");
            if (a?.Profile is not null && string.IsNullOrWhiteSpace(a.Profile))
                Problem("profile", "must name a profile");
            else if (a?.Profile is not null && hasScript)
                Problem("profile", "is only for a prompt action");
            else if (a?.Profile is not null)
            {
                profileReadOnly ??= ProjectConfigReader.ReadAgentProfiles(projectRoot).Profiles.ToDictionary(p => p.Name, p => p.ReadOnly);
                if (!profileReadOnly.TryGetValue(a.Profile.Trim(), out var readOnly))
                    Problem("profile", $"'{a.Profile.Trim()}' is not a profile in agent.profiles of .magnaflow/config.yml");
                else if (a.Tree?.Trim() == "none" && !readOnly)
                    Problem("tree", $"none on a prompt action needs a profile with access: read; profile '{a.Profile.Trim()}' has access: write");
            }
            var treeNone = a?.Tree is not null && a.Tree.Trim() == "none";
            if (a?.Tree is not null && !treeNone)
                Problem("tree", $"'{a.Tree.Trim()}' must be none (or left out)");
            else if (treeNone && hasPrompt && !hasScript && string.IsNullOrWhiteSpace(a?.Profile))
                Problem("tree", "none on a prompt action needs a profile with access: read");
            var description = string.IsNullOrWhiteSpace(a?.Description) ? null : a.Description.Trim();
            if (problems.Count > 0)
            {
                result.Add(new ActionLite(name, description, "", "", string.Join("; ", problems)));
                continue;
            }

            var schedule = a!.EveryMinutes is { } n ? $"every {n} min"
                : a.At is { } at ? $"daily {at.Trim()}"
                : a.Cron is { } cron ? $"cron {cron.Trim()}"
                : "manual";
            if (!string.IsNullOrWhiteSpace(a.Condition))
                schedule += $" · if {a.Condition.Trim()}";
            if (a.Profile is not null)
                schedule += $" · profile {a.Profile.Trim()}";
            if (treeNone)
                schedule += " · no tree";
            result.Add(new ActionLite(name, description, hasScript ? "script" : "prompt", schedule));
        }

        return (result, null);
    }

    /// <summary>Null when the action never ran nor was refused, or the file cannot be read.</summary>
    public static ActionLastLite? LoadLast(string projectRoot, string name)
    {
        var path = Path.Combine(Directory(projectRoot), $"{name}.last.yml");
        try
        {
            if (!File.Exists(path))
                return null;
            var dto = Deserializer().Deserialize<LastDto>(File.ReadAllText(path));
            return dto is null ? null : new ActionLastLite(dto.RunAt, dto.Trigger, dto.Result, dto.DurationSeconds, dto.RefusedAt, dto.Refused,
                dto.SkippedAt, dto.Skipped);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IDeserializer Deserializer() => new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private sealed class FileDto
    {
        public Dictionary<string, ActionDto?>? Actions { get; set; }
    }

    private sealed class ActionDto
    {
        public string? Description { get; set; }
        public string? Script { get; set; }
        public string? Prompt { get; set; }
        public int? EveryMinutes { get; set; }
        public string? At { get; set; }
        public string? Cron { get; set; }
        public int? TimeoutMinutes { get; set; }
        public string? Condition { get; set; }
        public List<string>? ConditionArgs { get; set; }
        public string? Profile { get; set; }
        public string? Tree { get; set; }
    }

    private sealed class LastDto
    {
        public string? RunAt { get; set; }
        public string? Trigger { get; set; }
        public string? Result { get; set; }
        public int? DurationSeconds { get; set; }
        public string? RefusedAt { get; set; }
        public string? Refused { get; set; }
        public string? SkippedAt { get; set; }
        public string? Skipped { get; set; }
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MagnaFlow.WorkerController.Actions;

/// <summary>One validated entry under `actions:` (docs/specs/concepts/actions.md "The file").
/// Exactly one of Script and Prompt is set; at most one of EveryMinutes, At and Cron. Condition (with
/// ConditionArgs) only on a scheduled action: only `--trigger schedule` evaluates it. The worker
/// only validates Cron; mf-watch decides when an action runs. Profile (prompt actions only) names
/// an entry of `agent.profiles` in config.yml; whether it exists is checked when the action runs.
/// TimeoutWritten: the action has its own timeout_minutes, which then wins over the profile's.
/// TreeNone (`tree: none`): the action does not touch the working tree, so the guards do not apply
/// and mf-watch may run it beside a worker run; a prompt action then needs a profile, whose
/// `access: read` is checked when the action runs.</summary>
public sealed record ActionDefinition(
    string Name,
    string? Description,
    string? Script,
    IReadOnlyList<string> Args,
    string? Prompt,
    int? EveryMinutes,
    TimeOnly? At,
    TimeSpan Timeout,
    string? Condition,
    IReadOnlyList<string> ConditionArgs,
    CronExpression? Cron = null,
    string? Profile = null,
    bool TimeoutWritten = false,
    bool TreeNone = false);

/// <summary>actions.yml parsed. Error is set only when the file as a whole is unusable (missing,
/// invalid YAML, no `actions:` section); then Actions is null. Otherwise Actions holds the valid
/// definitions in file order and Invalid each other action's problems (`&lt;field&gt; &lt;message&gt;`):
/// validation is per action.</summary>
public sealed record ActionsFileResult(
    IReadOnlyList<ActionDefinition>? Actions,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Invalid,
    string? Error);

/// <summary>
/// .magnaflow/actions.yml — a project's own named jobs. Optional: a project without the file has
/// no actions. Loaded the same way as ProjectConfig; every validation error names the action and
/// the field, so a human can fix the file from the message alone. An invalid action does not
/// invalidate the others.
/// </summary>
public static class ActionsFile
{
    public static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);
    public const int DefaultTimeoutMinutes = 30;

    public static string PathFor(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "actions.yml");

    public static ActionsFileResult Load(string projectRoot)
    {
        var path = PathFor(projectRoot);
        if (!File.Exists(path))
            return Failed($"no actions file found at {path}");
        return Parse(File.ReadAllText(path), path);
    }

    private static ActionsFileResult Failed(string error) => new(null, new Dictionary<string, IReadOnlyList<string>>(), error);

    public static ActionsFileResult Parse(string yaml, string path)
    {
        FileDto? dto;
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();
            dto = deserializer.Deserialize<FileDto>(yaml);
        }
        catch (Exception ex)
        {
            return Failed($"invalid YAML in {path}: {ex.Message}");
        }

        if (dto?.Actions is null)
            return Failed($"{path} has no 'actions:' section");

        var invalid = new Dictionary<string, IReadOnlyList<string>>();
        var actions = new List<ActionDefinition>();
        foreach (var (name, a) in dto.Actions)
        {
            var problems = new List<string>();
            void Problem(string field, string message) => problems.Add($"{field} {message}");

            if (!NamePattern.IsMatch(name))
                Problem("name", "must match [a-z0-9][a-z0-9-]*");
            if (a is null)
            {
                Problem("script/prompt", "is missing (set exactly one)");
                invalid[name] = problems;
                continue;
            }

            var hasScript = !string.IsNullOrWhiteSpace(a.Script);
            var hasPrompt = !string.IsNullOrWhiteSpace(a.Prompt);
            if (hasScript == hasPrompt)
                Problem("script/prompt", hasScript ? "are both set (set exactly one)" : "is missing (set exactly one)");

            var schedules = new List<string>();
            if (a.EveryMinutes is not null) schedules.Add("every_minutes");
            if (a.At is not null) schedules.Add("at");
            if (a.Cron is not null) schedules.Add("cron");
            if (schedules.Count > 1)
                Problem("schedule", $"sets {string.Join(", ", schedules)}; set at most one of every_minutes, at and cron");
            if (a.EveryMinutes is <= 0)
                Problem("every_minutes", "must be a positive integer");

            TimeOnly? at = null;
            if (a.At is not null)
            {
                if (TimeOnly.TryParseExact(a.At.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    at = parsed;
                else
                    Problem("at", $"'{a.At}' is not a time as HH:mm");
            }

            CronExpression? cron = null;
            if (a.Cron is not null && !CronExpression.TryParse(a.Cron, out cron, out var cronError))
                Problem("cron", $"'{a.Cron}': {cronError}");

            if (a.TimeoutMinutes is <= 0)
                Problem("timeout_minutes", "must be a positive integer");

            if (a.Condition is not null && string.IsNullOrWhiteSpace(a.Condition))
                Problem("condition", "must name a script");
            if (a.ConditionArgs is not null && a.Condition is null)
                Problem("condition_args", "needs condition");
            if (!string.IsNullOrWhiteSpace(a.Condition) && schedules.Count == 0)
                Problem("condition", "needs every_minutes, at or cron (only a scheduled run evaluates it)");

            if (a.Profile is not null && string.IsNullOrWhiteSpace(a.Profile))
                Problem("profile", "must name a profile");
            else if (a.Profile is not null && hasScript)
                Problem("profile", "is only for a prompt action");

            var treeNone = a.Tree is not null && a.Tree.Trim() == "none";
            if (a.Tree is not null && !treeNone)
                Problem("tree", $"'{a.Tree.Trim()}' must be none (or left out)");
            else if (treeNone && hasPrompt && !hasScript && string.IsNullOrWhiteSpace(a.Profile))
                Problem("tree", "none on a prompt action needs a profile with access: read");

            if (problems.Count > 0)
            {
                invalid[name] = problems;
                continue;
            }

            actions.Add(new ActionDefinition(
                name,
                string.IsNullOrWhiteSpace(a.Description) ? null : a.Description.Trim(),
                hasScript ? a.Script!.Trim() : null,
                a.Args ?? [],
                hasPrompt ? a.Prompt : null,
                a.EveryMinutes,
                at,
                TimeSpan.FromMinutes(a.TimeoutMinutes ?? DefaultTimeoutMinutes),
                a.Condition?.Trim(),
                a.ConditionArgs ?? [],
                cron,
                a.Profile?.Trim(),
                a.TimeoutMinutes is not null,
                treeNone));
        }

        return new ActionsFileResult(actions, invalid, null);
    }

    private sealed class FileDto
    {
        public Dictionary<string, ActionDto?>? Actions { get; set; }
    }

    private sealed class ActionDto
    {
        public string? Description { get; set; }
        public string? Script { get; set; }
        public List<string>? Args { get; set; }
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
}

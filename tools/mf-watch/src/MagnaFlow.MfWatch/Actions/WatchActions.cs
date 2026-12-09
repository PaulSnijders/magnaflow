using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MagnaFlow.MfWatch.Actions;

/// <summary>What mf-watch needs of an action: its name and its schedule (at most one of the three).
/// None set is manual only. TreeNone (`tree: none`): it does not touch the working tree, so it may
/// run beside a worker run.</summary>
public sealed record WatchAction(string Name, int? EveryMinutes, TimeOnly? At, CronExpression? Cron = null, bool TreeNone = false)
{
    public bool IsScheduled => EveryMinutes is not null || At is not null || Cron is not null;
}

/// <summary>actions.yml as mf-watch reads it. Error is set only when the file as a whole is unusable
/// (invalid YAML, no `actions:` section); then Actions is null. Otherwise Actions holds the valid
/// actions and Invalid every other one with its error, both in file order: validation is per action.</summary>
public sealed record WatchActionsFile(IReadOnlyList<WatchAction>? Actions, IReadOnlyList<(string Name, string Error)> Invalid, string? Error);

/// <summary>
/// mf-watch's own reader of .magnaflow/actions.yml (docs/specs/concepts/actions.md). It validates
/// every rule mf-worker does, so an action the worker would refuse is skipped here (one log line),
/// not spawned into an exit 2 on every poll; what an action *does* is mf-worker's business. Duplicated rather than referenced, like every other file format mf-watch
/// shares with the worker. Plus the two machine-local files per action it touches: the request
/// (consumed) and last.yml's `run_at`/`skipped_at` (read).
/// </summary>
public static class WatchActions
{
    private static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);

    public static string FilePath(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "actions.yml");

    public static string Directory(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "actions");

    public static string RequestPath(string projectRoot, string name) => Path.Combine(Directory(projectRoot), $"{name}.request");

    public static WatchActionsFile Load(string projectRoot)
    {
        Dictionary<string, ActionDto?>? actions;
        try
        {
            actions = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build()
                .Deserialize<FileDto>(File.ReadAllText(FilePath(projectRoot)))?.Actions;
        }
        catch (Exception ex)
        {
            return new WatchActionsFile(null, [], ex.Message.ReplaceLineEndings(" "));
        }
        if (actions is null)
            return new WatchActionsFile(null, [], "no 'actions:' section");

        var result = new List<WatchAction>();
        var invalid = new List<(string Name, string Error)>();
        foreach (var (name, a) in actions)
        {
            var (action, error) = Validate(name, a);
            if (action is not null)
                result.Add(action);
            else
                invalid.Add((name, error!));
        }
        return new WatchActionsFile(result, invalid, null);
    }

    /// <summary>One action's rules; the first broken one is its error. Mirrors mf-worker's rules, so
    /// a bad action is one "action skipped" line, not a worker exit 2 on every poll.</summary>
    private static (WatchAction? Action, string? Error) Validate(string name, ActionDto? a)
    {
        if (!NamePattern.IsMatch(name))
            return (null, "name must match [a-z0-9][a-z0-9-]*");
        var hasScript = !string.IsNullOrWhiteSpace(a?.Script);
        var hasPrompt = !string.IsNullOrWhiteSpace(a?.Prompt);
        if (hasScript == hasPrompt)
            return (null, hasScript ? "script/prompt are both set (set exactly one)" : "script/prompt is missing (set exactly one)");
        if (a?.TimeoutMinutes is <= 0)
            return (null, "timeout_minutes must be a positive integer");
        var set = new List<string>();
        if (a?.EveryMinutes is not null) set.Add("every_minutes");
        if (a?.At is not null) set.Add("at");
        if (a?.Cron is not null) set.Add("cron");
        if (set.Count > 1)
            return (null, $"schedule sets {string.Join(", ", set)}; set at most one of every_minutes, at and cron");
        if (a?.EveryMinutes is <= 0)
            return (null, "every_minutes must be a positive integer");
        TimeOnly? at = null;
        if (a?.At is not null)
        {
            if (!TimeOnly.TryParseExact(a.At.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return (null, $"at '{a.At}' is not a time as HH:mm");
            at = parsed;
        }
        CronExpression? cron = null;
        if (a?.Cron is not null && !CronExpression.TryParse(a.Cron, out cron, out var cronError))
            return (null, $"cron '{a.Cron}': {cronError}");
        if (a?.Condition is not null && string.IsNullOrWhiteSpace(a.Condition))
            return (null, "condition must name a script");
        if (a?.ConditionArgs is not null && a.Condition is null)
            return (null, "condition_args needs condition");
        if (!string.IsNullOrWhiteSpace(a?.Condition) && set.Count == 0)
            return (null, "condition needs every_minutes, at or cron (only a scheduled run evaluates it)");
        // Whether the profile exists is config.yml's business, which mf-watch never reads:
        // mf-worker refuses an unknown one with exit 2.
        if (a?.Profile is not null && string.IsNullOrWhiteSpace(a.Profile))
            return (null, "profile must name a profile");
        if (a?.Profile is not null && hasScript)
            return (null, "profile is only for a prompt action");
        // Whether that profile has `access: read` is config.yml's business too.
        var treeNone = a?.Tree is not null && a.Tree.Trim() == "none";
        if (a?.Tree is not null && !treeNone)
            return (null, $"tree '{a.Tree.Trim()}' must be none (or left out)");
        if (treeNone && hasPrompt && string.IsNullOrWhiteSpace(a?.Profile))
            return (null, "tree none on a prompt action needs a profile with access: read");
        return (new WatchAction(name, a?.EveryMinutes, at, cron, treeNone), null);
    }

    /// <summary>The names of every pending request, in ordinal order.</summary>
    public static IReadOnlyList<string> PendingRequests(string projectRoot)
    {
        var dir = Directory(projectRoot);
        if (!System.IO.Directory.Exists(dir))
            return [];
        return [.. System.IO.Directory.EnumerateFiles(dir, "*.request")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>When the action's slot was last settled: the later of `run_at` and `skipped_at`
    /// from &lt;name&gt;.last.yml (a condition skip settles it like a run); either one when the other
    /// is missing; null when both are missing or the file is unreadable (never run).</summary>
    public static DateTimeOffset? LastSettledAt(string projectRoot, string name)
    {
        var path = Path.Combine(Directory(projectRoot), $"{name}.last.yml");
        try
        {
            if (!File.Exists(path))
                return null;
            var dto = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build()
                .Deserialize<LastDto>(File.ReadAllText(path));
            var runAt = ParseTime(dto?.RunAt);
            var skippedAt = ParseTime(dto?.SkippedAt);
            return runAt is null ? skippedAt
                : skippedAt is null ? runAt
                : runAt > skippedAt ? runAt : skippedAt;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static DateTimeOffset? ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private sealed class FileDto
    {
        public Dictionary<string, ActionDto?>? Actions { get; set; }
    }

    private sealed class ActionDto
    {
        public string? Script { get; set; }
        public string? Prompt { get; set; }
        public int? TimeoutMinutes { get; set; }
        public int? EveryMinutes { get; set; }
        public string? At { get; set; }
        public string? Cron { get; set; }
        public string? Condition { get; set; }
        public List<string>? ConditionArgs { get; set; }
        public string? Profile { get; set; }
        public string? Tree { get; set; }
    }

    private sealed class LastDto
    {
        public string? RunAt { get; set; }
        public string? SkippedAt { get; set; }
    }
}

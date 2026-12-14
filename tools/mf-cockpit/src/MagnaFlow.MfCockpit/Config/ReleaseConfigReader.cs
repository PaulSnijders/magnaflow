using System.Text.RegularExpressions;
using MagnaFlow.MfCockpit.Actions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace MagnaFlow.MfCockpit.Config;

/// <summary>One environment of the chain, in config order. An invalid one keeps its place and
/// carries its problems in Error (joined by "; "); its fields are then whatever was written.</summary>
public sealed record ReleaseEnvironment(string? Name, string? Label, string? Url, string? Link, string? Error);

/// <summary>One step on the arrow between two neighbouring environments. Confirm is always filled
/// (the default question when not written).</summary>
public sealed record ReleaseStep(string? Action, string? Label, string? From, string? To, string Confirm, string? Error);

/// <summary>The `release:` section. Configured false: no key (or a file that does not parse, the
/// Run card's tolerance). Error: the section itself is malformed, the lists are then empty.</summary>
public sealed record ReleaseConfig(bool Configured, string? Error, IReadOnlyList<ReleaseEnvironment> Environments, IReadOnlyList<ReleaseStep> Steps)
{
    public static readonly ReleaseConfig NotConfigured = new(false, null, [], []);
}

/// <summary>
/// The cockpit's reader of the `release:` section of .magnaflow/config.yml
/// (docs/specs/concepts/release.md "The section"). Validation is per item, as for actions: an
/// invalid environment or step keeps its place and shows its error, the others work. Only the
/// cockpit reads this section; mf-worker, mf-watch and mf-run ignore it.
/// </summary>
public static class ReleaseConfigReader
{
    private static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);

    public static ReleaseConfig Read(string projectRoot)
    {
        string content;
        try
        {
            var path = ProjectConfigReader.ConfigPath(projectRoot);
            if (!File.Exists(path))
                return ReleaseConfig.NotConfigured;
            content = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ReleaseConfig.NotConfigured;
        }
        return Parse(content, projectRoot);
    }

    public static ReleaseConfig Parse(string content, string projectRoot)
    {
        Dictionary<object, object?>? root;
        try
        {
            root = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object?>>(content);
        }
        catch (YamlException)
        {
            return ReleaseConfig.NotConfigured;
        }
        if (root is null || !root.TryGetValue("release", out var section))
            return ReleaseConfig.NotConfigured;

        if (section is not IDictionary<object, object?> map)
            return Malformed("release: must be a mapping with environments and steps");
        var envRaw = Get(map, "environments");
        var stepRaw = Get(map, "steps");
        if (envRaw is not null && envRaw is not IList<object?>)
            return Malformed("release.environments must be a list");
        if (stepRaw is not null && stepRaw is not IList<object?>)
            return Malformed("release.steps must be a list");

        var environments = ReadEnvironments((IList<object?>?)envRaw ?? []);
        var steps = ReadSteps((IList<object?>?)stepRaw ?? [], environments, projectRoot);
        return new ReleaseConfig(true, null, environments, steps);
    }

    private static ReleaseConfig Malformed(string error) => new(true, error, [], []);

    private static List<ReleaseEnvironment> ReadEnvironments(IList<object?> items)
    {
        var result = new List<ReleaseEnvironment>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is not IDictionary<object, object?> e)
            {
                result.Add(new ReleaseEnvironment(null, null, null, null, "an environment must be a mapping with name, label and url"));
                continue;
            }
            var name = Text(e, "name");
            var label = Text(e, "label");
            var url = Text(e, "url");
            var link = Text(e, "link");
            var problems = new List<string>();
            if (name is null)
                problems.Add("name is missing");
            else if (!NamePattern.IsMatch(name))
                problems.Add("name must match [a-z0-9][a-z0-9-]*");
            else if (!seen.Add(name))
                problems.Add($"name '{name}' is used twice");
            if (label is null)
                problems.Add("label is missing");
            if (url is null)
                problems.Add("url is missing");
            else if (!IsHttpUrl(url))
                problems.Add($"url '{url}' is not an absolute http or https URL");
            if (Get(e, "link") is not null && (link is null || !IsHttpUrl(link)))
                problems.Add($"link '{link}' is not an absolute http or https URL");

            result.Add(problems.Count > 0
                ? new ReleaseEnvironment(name, label, url, link ?? url, string.Join("; ", problems))
                : new ReleaseEnvironment(name, label, url, link ?? url, null));
        }
        return result;
    }

    private static List<ReleaseStep> ReadSteps(IList<object?> items, List<ReleaseEnvironment> environments, string projectRoot)
    {
        var result = new List<ReleaseStep>();
        if (items.Count == 0)
            return result;
        var (actions, actionsError) = ActionsFileLite.Load(projectRoot);

        foreach (var item in items)
        {
            if (item is not IDictionary<object, object?> s)
            {
                result.Add(new ReleaseStep(null, null, null, null, "?", "a step must be a mapping with action, label, from and to"));
                continue;
            }
            var action = Text(s, "action");
            var label = Text(s, "label");
            var from = Text(s, "from");
            var to = Text(s, "to");
            var problems = new List<string>();

            if (action is null)
                problems.Add("action is missing");
            else
            {
                var found = actions?.FirstOrDefault(a => a.Name == action);
                if (found is null)
                    problems.Add(actionsError is not null
                        ? $"action '{action}': .magnaflow/actions.yml is invalid ({actionsError})"
                        : $"action '{action}' is not an action in .magnaflow/actions.yml");
                else if (found.Error is not null)
                    problems.Add($"action '{action}' is invalid in .magnaflow/actions.yml");
            }
            if (label is null)
                problems.Add("label is missing");

            var fromIndex = EnvironmentIndex(environments, from, "from", problems);
            var toIndex = EnvironmentIndex(environments, to, "to", problems);
            if (fromIndex >= 0 && toIndex >= 0)
            {
                if (fromIndex == toIndex)
                    problems.Add("from and to must be two different environments");
                else if (Math.Abs(fromIndex - toIndex) != 1)
                    problems.Add($"from '{from}' and to '{to}' are not neighbours in environments");
            }

            var confirm = Text(s, "confirm") ?? DefaultConfirm(label ?? action ?? "?",
                LabelOf(environments, fromIndex, from), LabelOf(environments, toIndex, to));
            result.Add(new ReleaseStep(action, label, from, to, confirm, problems.Count > 0 ? string.Join("; ", problems) : null));
        }
        return result;
    }

    public static string DefaultConfirm(string label, string fromLabel, string toLabel) => $"{label}: {fromLabel} → {toLabel}?";

    /// <summary>The index of the first environment named so, or -1 with a problem added: missing,
    /// unknown, or an invalid environment (a step on it is invalid).</summary>
    private static int EnvironmentIndex(List<ReleaseEnvironment> environments, string? name, string field, List<string> problems)
    {
        if (name is null)
        {
            problems.Add($"{field} is missing");
            return -1;
        }
        var index = environments.FindIndex(e => e.Name == name);
        if (index < 0)
        {
            problems.Add($"{field} '{name}' is not an environment");
            return -1;
        }
        if (environments[index].Error is not null)
        {
            problems.Add($"{field} '{name}' is an invalid environment");
            return -1;
        }
        return index;
    }

    private static string LabelOf(List<ReleaseEnvironment> environments, int index, string? name) =>
        index >= 0 ? environments[index].Label ?? name ?? "?" : name ?? "?";

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static object? Get(IDictionary<object, object?> map, string key) =>
        map.TryGetValue(key, out var v) ? v : null;

    /// <summary>A trimmed scalar, or null when missing, blank or not a scalar.</summary>
    private static string? Text(IDictionary<object, object?> map, string key) =>
        Get(map, key) is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}

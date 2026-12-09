using System.Globalization;
using System.Text.RegularExpressions;

namespace MagnaFlow.WorkerController.Agents;

/// <summary>One validated entry under `agent.profiles` in .magnaflow/config.yml
/// (docs/specs/concepts/agent-profiles.md). Instructions is repo-relative with forward slashes.
/// CommittedFiles is `files: committed`: the agent starts in the committed view
/// (<see cref="CommittedView"/>) and not in the project root.</summary>
public sealed record AgentProfile(
    string Name,
    bool ReadOnly,
    string? Instructions,
    IReadOnlyList<string> Commands,
    IReadOnlyList<string> Args,
    int? TimeoutMinutes,
    bool CommittedFiles = false);

/// <summary>
/// `agent.profiles`: the rules of the section and the argv a profile becomes. This file is
/// duplicated in mf-worker and mf-cockpit, identical apart from the namespace, like
/// CronExpression.cs: there is no shared library between the tools.
/// The read flags are what docs/specs/concepts/agent-profiles.md found to be a real refusal in
/// Claude Code. They come last in argv because a later flag wins there, and a read profile's own
/// args are held to <see cref="ReadArgFlags"/> because some flags add up instead.
/// </summary>
public static class AgentProfiles
{
    public static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);

    /// <summary>A bare command name: no path, no spaces, no arguments.</summary>
    public static readonly Regex CommandPattern = new("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled);

    /// <summary>The only flags a read profile's `args` may hold: none of them can widen it.</summary>
    public static readonly IReadOnlyList<string> ReadArgFlags =
    [
        "--model", "--effort", "--fallback-model", "--max-budget-usd",
        "--disallowedTools", "--disallowed-tools", "--append-system-prompt",
    ];

    private static readonly string[] Keys = ["access", "instructions", "commands", "args", "timeout_minutes", "files"];

    /// <summary>
    /// Validates the raw YAML value of `agent.profiles` (as YamlDotNet gives an untyped node:
    /// dictionaries, lists and strings). Every problem is added to <paramref name="invalid"/> as
    /// `agent.profiles.&lt;name&gt;.&lt;key&gt; &lt;message&gt;`; a profile with a problem is left out of the result.
    /// A missing section (null) is no profiles.
    /// </summary>
    public static IReadOnlyList<AgentProfile> Parse(object? raw, string projectRoot, List<string> invalid)
    {
        var result = new List<AgentProfile>();
        if (raw is null)
            return result;
        if (raw is not IDictionary<object, object> map)
        {
            invalid.Add("agent.profiles must be a mapping of profile names");
            return result;
        }

        foreach (var (key, value) in map)
        {
            var name = key?.ToString() ?? "";
            var where = $"agent.profiles.{name}";
            var before = invalid.Count;

            if (!NamePattern.IsMatch(name))
                invalid.Add($"{where}: the name must match [a-z0-9][a-z0-9-]*");
            if (value is not IDictionary<object, object> p)
            {
                invalid.Add($"{where} must be a mapping with access:");
                continue;
            }

            var unknown = p.Keys.Select(k => k?.ToString() ?? "").Where(k => !Keys.Contains(k)).ToList();
            if (unknown.Count > 0)
                invalid.Add($"{where} has unknown key(s) {string.Join(", ", unknown)} (only {string.Join(", ", Keys)})");

            var access = p.TryGetValue("access", out var a) ? a as string : null;
            if (access is not ("read" or "write"))
                invalid.Add($"{where}.access must be read or write");
            var readOnly = access != "write";

            string? instructions = null;
            if (p.TryGetValue("instructions", out var rawInstructions))
            {
                var problem = NormalizeInstructions(rawInstructions, projectRoot, out instructions);
                if (problem is not null)
                    invalid.Add($"{where}.instructions {problem}");
            }

            var commands = StringList(p, "commands", where, invalid);
            if (commands.Count > 0 && access == "write")
                invalid.Add($"{where}.commands is only for access: read (a write profile is not limited to named commands)");
            foreach (var command in commands.Where(c => !CommandPattern.IsMatch(c)))
                invalid.Add($"{where}.commands: '{command}' must be a bare command name (no path, spaces or arguments)");

            var args = StringList(p, "args", where, invalid);
            if (access == "read")
            {
                foreach (var flag in args.Where(x => x.StartsWith('-')).Select(x => x.Split('=')[0]).Where(f => !ReadArgFlags.Contains(f)).Distinct())
                    invalid.Add($"{where}.args: '{flag}' is not allowed with access: read (only {string.Join(", ", ReadArgFlags)})");
            }

            int? timeout = null;
            if (p.TryGetValue("timeout_minutes", out var rawTimeout))
            {
                if (int.TryParse(rawTimeout as string, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes >= 1)
                    timeout = minutes;
                else
                    invalid.Add($"{where}.timeout_minutes must be at least 1");
            }

            var committed = false;
            if (p.TryGetValue("files", out var rawFiles))
            {
                if (rawFiles as string != "committed")
                    invalid.Add($"{where}.files must be committed (or left out: the project directory)");
                else if (access == "write")
                    invalid.Add($"{where}.files is only for access: read (a write profile works in the real tree)");
                else
                    committed = true;
            }

            if (invalid.Count == before)
                result.Add(new AgentProfile(name, readOnly, instructions, commands, args, timeout, committed));
        }
        return result;
    }

    /// <summary>
    /// The argv that follows the caller's own (`-p --output-format …`, `--resume`).
    /// A read profile: its args, the instructions, then the fixed flags. A write profile:
    /// <paramref name="agentArgs"/>, its args, the instructions.
    /// <paramref name="chat"/> is the cockpit chat: always the read flags, in plan mode and without
    /// a shell, whatever the profile's access; a write profile's unchecked args are left out.
    /// `files` is not in here: it changes the directory the agent starts in, never a flag.
    /// </summary>
    public static IReadOnlyList<string> Argv(AgentProfile profile, IReadOnlyList<string> agentArgs, string projectRoot, bool chat)
    {
        var argv = new List<string>();
        var read = profile.ReadOnly || chat;
        if (!read)
            argv.AddRange(agentArgs);
        if (profile.ReadOnly || !chat)
            argv.AddRange(profile.Args);
        if (profile.Instructions is not null)
        {
            argv.Add("--append-system-prompt-file");
            argv.Add(Path.GetFullPath(Path.Combine(projectRoot, profile.Instructions)));
        }
        if (!read)
            return argv;

        var shell = !chat && profile.Commands.Count > 0;
        argv.Add("--restricted");
        argv.Add("--permission-mode");
        argv.Add(chat ? "plan" : "dontAsk");
        argv.Add("--tools");
        argv.Add(shell ? "Read,Grep,Glob,Bash" : "Read,Grep,Glob");
        if (shell)
        {
            foreach (var command in profile.Commands)
            {
                argv.Add("--allowedTools");
                argv.Add($"Bash({command} *)");
            }
        }
        argv.Add("--strict-mcp-config");
        argv.Add("--permission-prompts");
        argv.Add("none");
        return argv;
    }

    private static List<string> StringList(IDictionary<object, object> profile, string key, string where, List<string> invalid)
    {
        if (!profile.TryGetValue(key, out var raw) || raw is null)
            return [];
        if (raw is not IList<object> list || list.Any(x => x is not string s || string.IsNullOrWhiteSpace(s)))
        {
            invalid.Add($"{where}.{key} must be a list of non-empty strings");
            return [];
        }
        return list.Select(x => ((string)x).Trim()).ToList();
    }

    /// <summary>A repo-relative file that exists: '\' becomes '/', a leading "./" is dropped;
    /// absolute paths and ".." segments are refused.</summary>
    private static string? NormalizeInstructions(object? raw, string projectRoot, out string? normalized)
    {
        normalized = null;
        if (raw is not string text || string.IsNullOrWhiteSpace(text))
            return "must name a file";
        var p = text.Trim().Replace('\\', '/');
        if (p.StartsWith('/') || (p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':'))
            return $"'{text}' is absolute (the path is relative to the repo root)";
        while (p.StartsWith("./")) p = p[2..];
        if (p.Split('/').Contains(".."))
            return $"'{text}' contains '..'";
        if (!File.Exists(Path.Combine(projectRoot, p)))
            return $"'{text}' does not exist";
        normalized = p;
        return null;
    }
}

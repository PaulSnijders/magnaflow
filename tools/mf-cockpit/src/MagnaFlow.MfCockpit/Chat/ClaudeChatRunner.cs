using System.Text.Json;
using MagnaFlow.MfCockpit.Agents;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// Drives `claude -p --output-format stream-json --verbose --permission-mode plan`, mirroring
/// MagnaFlow.WorkerController.Agents.ClaudeCodeRunner's stream-json harvesting.
/// A project with a `chat` profile in its config.yml (docs/specs/concepts/agent-profiles.md) runs
/// under that profile's read flags, a real boundary; cockpit.chat.args is then not used. Without
/// one the chat is as before: cockpit.chat.args plus plan mode. The CLI lets the last flag win, so
/// there `--permission-mode plan` is the last flag of the argv and a `--permission-mode` in
/// cockpit.chat.args is dropped: config cannot remove plan mode. A `chat` profile that is written
/// but invalid starts no agent at all, so a typo never widens the chat.
/// A profile with `files: committed` starts the agent in the committed view
/// (<see cref="CommittedView"/>); when that cannot be prepared no agent starts either.
/// </summary>
public sealed class ClaudeChatRunner(
    IProcessRunner processRunner,
    ChatConfig config,
    Func<string, Task<(string? Path, string? Error)>>? prepareCommittedView = null) : IChatRunner
{
    private readonly Func<string, Task<(string? Path, string? Error)>> _prepareCommittedView =
        prepareCommittedView ?? (root => CommittedView.PrepareAsync(processRunner, root));

    public Task<ChatRunResult> RunAsync(
        string projectRoot,
        string message,
        string? resumeSessionId,
        Action<string> onRawOutputLine,
        CancellationToken cancellationToken = default) =>
        RunAsync(projectRoot, message, resumeSessionId, null, onRawOutputLine, cancellationToken);

    public async Task<ChatRunResult> RunAsync(
        string projectRoot,
        string message,
        string? resumeSessionId,
        string? profileName,
        Action<string> onRawOutputLine,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "-p", "--output-format", "stream-json", "--verbose" };
        var timeout = config.Timeout;
        var directory = projectRoot;
        var read = ProjectConfigReader.ReadAgentProfiles(projectRoot);
        var profile = read.Profiles.FirstOrDefault(p => p.Name == (profileName ?? "chat"));
        if (profileName is not null && profile is not { ReadOnly: true })
        {
            // The chat's stored profile is gone, invalid or no longer read-only: never run wider.
            return new ChatRunResult(2, resumeSessionId, null, false,
                $"The chat did not run: {ChatTurn.ProfileProblem(projectRoot, profileName)}");
        }
        if (profile is not null)
        {
            // Unchanged from 0044: the profile's own read flags come last and carry plan mode.
            args.AddRange(PlanMode);
            AddResume(args, resumeSessionId);
            args.AddRange(AgentProfiles.Argv(profile, [], projectRoot, chat: true));
            if (profile.TimeoutMinutes is { } minutes)
                timeout = TimeSpan.FromMinutes(minutes);
            if (profile.CommittedFiles)
            {
                // Never the project root instead: that is what the profile keeps the agent out of.
                var (view, viewError) = await _prepareCommittedView(projectRoot);
                if (view is null)
                    return new ChatRunResult(2, resumeSessionId, null, false,
                        $"The chat did not run: the committed files could not be prepared: {viewError}");
                directory = view;
            }
        }
        else if (read.ChatWritten)
        {
            var problems = read.Invalid.Where(p => p.StartsWith("agent.profiles.chat", StringComparison.Ordinal)
                || p.StartsWith("agent.profiles ", StringComparison.Ordinal)).ToList();
            return new ChatRunResult(2, resumeSessionId, null, false,
                $"The chat did not run: .magnaflow/config.yml has an invalid chat profile: {string.Join("; ", problems)}");
        }
        else
        {
            AddResume(args, resumeSessionId);
            args.AddRange(WithoutPermissionMode(config.Args).Kept);
            args.AddRange(PlanMode);
        }

        string? sessionId = resumeSessionId;
        string? finalText = null;

        void OnLine(string line)
        {
            onRawOutputLine(line);
            TryHarvest(line, ref sessionId, ref finalText);
        }

        var result = await processRunner.RunExecutableAsync(
            config.Command, args, directory, OnLine, timeout, standardInput: message, cancellationToken);

        return new ChatRunResult(result.ExitCode, sessionId, finalText, result.TimedOut);
    }

    private const string PermissionModeFlag = "--permission-mode";

    private static readonly string[] PlanMode = [PermissionModeFlag, "plan"];

    private static void AddResume(List<string> args, string? resumeSessionId)
    {
        if (resumeSessionId is null)
            return;
        args.Add("--resume");
        args.Add(resumeSessionId);
    }

    /// <summary>cockpit.chat.args without any `--permission-mode`, in both forms: the flag with its
    /// value as the next element, and `--permission-mode=x` as one element. Dropped holds each
    /// removed value ("" when the flag had none), for the startup log line. Every other element is
    /// kept as written.</summary>
    public static (IReadOnlyList<string> Kept, IReadOnlyList<string> Dropped) WithoutPermissionMode(IReadOnlyList<string> args)
    {
        var kept = new List<string>();
        var dropped = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == PermissionModeFlag)
            {
                // The CLI takes the next element as the value whatever it looks like.
                dropped.Add(i + 1 < args.Count ? args[++i] : "");
            }
            else if (arg.StartsWith(PermissionModeFlag + "=", StringComparison.Ordinal))
                dropped.Add(arg[(PermissionModeFlag.Length + 1)..]);
            else
                kept.Add(arg);
        }
        return (kept, dropped);
    }

    /// <summary>The one cockpit-log line for a `--permission-mode` in cockpit.chat.args, or null
    /// when there is none. Written once at startup (Program.cs); the cockpit still starts.</summary>
    public static string? DroppedPermissionModeNotice(IReadOnlyList<string> args)
    {
        var dropped = WithoutPermissionMode(args).Dropped;
        if (dropped.Count == 0)
            return null;
        var named = string.Join(", ", dropped.Select(v => v.Length == 0 ? "--permission-mode (no value)" : $"--permission-mode {v}"));
        return $"config notice: cockpit.chat.args: dropped {named}; the chat always runs in plan mode";
    }

    // Mirrors MagnaFlow.WorkerController.Agents.ClaudeCodeRunner.TryHarvest: the final human-
    // readable reply is the "result" field of the stream's terminal {"type":"result",...} event,
    // not any concatenation of the raw lines (which include tool-call/system bookkeeping events
    // the chat UI has no business showing).
    private static void TryHarvest(string line, ref string? sessionId, ref string? finalText)
    {
        if (!line.TrimStart().StartsWith('{'))
            return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("session_id", out var sid) && sid.ValueKind == JsonValueKind.String)
                sessionId = sid.GetString();
            if (root.TryGetProperty("type", out var type) && type.ValueEquals("result")
                && root.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.String)
                finalText = res.GetString();
        }
        catch (JsonException)
        {
            // Not a JSON line; the client still sees it in the raw stream.
        }
    }
}

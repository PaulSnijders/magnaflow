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
/// one the chat is as before: plan mode plus cockpit.chat.args. A `chat` profile that is written
/// but invalid starts no agent at all, so a typo never widens the chat.
/// </summary>
public sealed class ClaudeChatRunner(IProcessRunner processRunner, ChatConfig config) : IChatRunner
{
    public async Task<ChatRunResult> RunAsync(
        string projectRoot,
        string message,
        string? resumeSessionId,
        Action<string> onRawOutputLine,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "-p", "--output-format", "stream-json", "--verbose", "--permission-mode", "plan" };
        if (resumeSessionId is not null)
        {
            args.Add("--resume");
            args.Add(resumeSessionId);
        }
        var timeout = config.Timeout;
        var read = ProjectConfigReader.ReadAgentProfiles(projectRoot);
        var profile = read.Profiles.FirstOrDefault(p => p.Name == "chat");
        if (profile is not null)
        {
            args.AddRange(AgentProfiles.Argv(profile, [], projectRoot, chat: true));
            if (profile.TimeoutMinutes is { } minutes)
                timeout = TimeSpan.FromMinutes(minutes);
        }
        else if (read.ChatWritten)
        {
            var problems = read.Invalid.Where(p => p.StartsWith("agent.profiles.chat", StringComparison.Ordinal)
                || p.StartsWith("agent.profiles ", StringComparison.Ordinal)).ToList();
            return new ChatRunResult(2, resumeSessionId, null, false,
                $"The chat did not run: .magnaflow/config.yml has an invalid chat profile: {string.Join("; ", problems)}");
        }
        else
            args.AddRange(config.Args);

        string? sessionId = resumeSessionId;
        string? finalText = null;

        void OnLine(string line)
        {
            onRawOutputLine(line);
            TryHarvest(line, ref sessionId, ref finalText);
        }

        var result = await processRunner.RunExecutableAsync(
            config.Command, args, projectRoot, OnLine, timeout, standardInput: message, cancellationToken);

        return new ChatRunResult(result.ExitCode, sessionId, finalText, result.TimedOut);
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

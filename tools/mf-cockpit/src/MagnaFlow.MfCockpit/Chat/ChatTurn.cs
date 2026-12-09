using System.Text;
using System.Text.RegularExpressions;
using MagnaFlow.MfCockpit.Agents;
using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Models;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// The chat's logic outside the endpoint lambdas (docs/specs/cockpit/chat.md): the resume
/// fallback of a message and the Make this a command prompt and parser.
/// </summary>
public static partial class ChatTurn
{
    public const string ResumeFailedNotice =
        "The earlier agent session could not be resumed; continuing in a fresh session.";

    /// <summary>The same, when the caller's history was put in front of the message.</summary>
    public const string ResumeFailedCarriedOverNotice =
        "The earlier agent session could not be resumed; the conversation was carried over into a fresh session.";

    /// <summary>The fixed heading the caller's history goes under. Owned by the cockpit.</summary>
    public const string HistoryHeading = "Earlier in this conversation:";

    public const string HistoryMessageHeading = "The new message:";

    /// <summary>The history is cut from the oldest end to this many characters in total.</summary>
    public const int HistoryMax = 60_000;

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex ClientPattern();

    public static bool IsValidClient(string client) => ClientPattern().IsMatch(client);

    /// <summary>Why <paramref name="profile"/> cannot run a chat, or null when it can: it must be a
    /// valid profile of the project with access: read. A caller never gets a write profile.</summary>
    public static string? ProfileProblem(string projectRoot, string profile)
    {
        var found = ProjectConfigReader.ReadAgentProfiles(projectRoot).Profiles.FirstOrDefault(p => p.Name == profile);
        if (found is null)
            return $"'{profile}' is not a valid profile in agent.profiles of .magnaflow/config.yml";
        return found.ReadOnly ? null : $"profile '{profile}' has access: write; the chat only runs a profile with access: read";
    }

    /// <summary>The value of a chat's `sessionFiles` for a session that ran in the committed view.</summary>
    public const string SessionInCommittedView = "committed";

    /// <summary>Whether the chat's profile (<paramref name="profile"/>, or `chat` when null) holds
    /// the agent to the committed files (`files: committed`).</summary>
    public static bool CommittedFiles(string projectRoot, string? profile) =>
        ProjectConfigReader.ReadAgentProfiles(projectRoot).Profiles
            .FirstOrDefault(p => p.Name == (profile ?? "chat")) is { CommittedFiles: true };

    /// <summary>The directory the chat's agent starts in: the committed view or the project root.</summary>
    public static string WorkingDirectory(string projectRoot, bool committedFiles) =>
        committedFiles ? CommittedView.PathFor(projectRoot) : Path.GetFullPath(projectRoot);

    /// <summary>A stored session that must not be resumed: the chat now runs in the committed view
    /// and the session ran in the project root. The agent CLI would resume it (it finds sessions
    /// across the worktrees of one repository), and with it everything it read there.</summary>
    public static bool SessionIsOutsideView(ChatRecord chat, bool committedFiles) =>
        committedFiles && chat.SessionId is not null && chat.SessionFiles != SessionInCommittedView;

    /// <summary>
    /// The message for a fresh agent session with the caller's history in front of it, or null
    /// when there is nothing to carry over. The history is untrusted text: every line is quoted
    /// (`> `), so nothing in it can pass for the cockpit's headings or for the message. Entries
    /// with another role than user/agent or without text are left out. Whole entries are dropped
    /// from the oldest end until the rest fits <see cref="HistoryMax"/>; when the newest alone is
    /// longer, its beginning is cut.
    /// </summary>
    public static string? WithHistory(IReadOnlyList<ChatHistoryEntry>? history, string message)
    {
        var kept = new List<(string Role, string Text)>();
        var total = 0;
        foreach (var entry in (history ?? []).Reverse())
        {
            if (entry?.Role is not ("user" or "agent") || string.IsNullOrWhiteSpace(entry.Text))
                continue;
            var text = entry.Text;
            if (total + text.Length > HistoryMax)
            {
                if (kept.Count == 0)
                    kept.Add((entry.Role, text[^HistoryMax..]));
                break;
            }
            total += text.Length;
            kept.Add((entry.Role, text));
        }
        if (kept.Count == 0)
            return null;
        kept.Reverse();

        var sb = new StringBuilder();
        sb.Append(HistoryHeading).Append("\n\n");
        foreach (var (role, text) in kept)
        {
            sb.Append("> ").Append(role == "user" ? "User:" : "Agent:").Append('\n');
            foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
                sb.Append("> ").Append(line).Append('\n');
            sb.Append('\n');
        }
        sb.Append(HistoryMessageHeading).Append("\n\n").Append(message);
        return sb.ToString();
    }

    public const string ResumeFailedCommandError = "the agent session could not be resumed";

    /// <summary>The fixed prompt Make this a command resumes the chat's session with
    /// (chat.md#make-this-a-command step 2). Owned by the cockpit; the agent only writes text,
    /// the cockpit writes the cmd file and its frontmatter.</summary>
    public const string CommandPrompt =
        "Write a command for the work discussed in this conversation, for a worker that will " +
        "implement it without seeing this chat, so include everything it needs to know. Follow the " +
        "shape of the latest cmd files in docs/prompts/ (read a few of them first). Answer with the " +
        "command only, no preamble and no closing remark, and no YAML frontmatter (the cockpit writes " +
        "it): the title alone on the first line, then a blank line, then the body with these " +
        "sections: context, what to change, what must not change, how to verify.";

    /// <summary>
    /// Runs one message. When it resumed a stored session and that run ended without a result,
    /// not timed out and not cancelled, the session is taken as lost: a notice is sent and stored,
    /// the stored sessionId is cleared and the same message runs once more without resume.
    /// <paramref name="freshMessage"/> is the message with the caller's history in front
    /// (<see cref="WithHistory"/>): it is what a run without a session gets, so the first message
    /// of a chat the server has no session for and the retry after a failed resume. A run that
    /// resumes gets the plain message.
    /// With <paramref name="committedFiles"/> a session that ran in the project root
    /// (<see cref="SessionIsOutsideView"/>) is taken as lost without trying it: the same notice,
    /// one fresh run.
    /// </summary>
    public static async Task<ChatRunResult> RunWithResumeFallbackAsync(
        IChatRunner runner,
        string projectRoot,
        string message,
        ChatRecord chat,
        Action<string> notice,
        Action<string> onLine,
        CancellationToken cancellationToken,
        string? freshMessage = null,
        bool committedFiles = false)
    {
        if (SessionIsOutsideView(chat, committedFiles))
        {
            var lost = freshMessage is null ? ResumeFailedNotice : ResumeFailedCarriedOverNotice;
            chat.Messages.Add(ChatMessage.Notice(lost));
            chat.SessionId = null;
            notice(lost);
        }
        var resumeId = chat.SessionId;
        var result = await runner.RunAsync(
            projectRoot, resumeId is null ? freshMessage ?? message : message, resumeId, chat.Profile, onLine, cancellationToken);

        if (resumeId is null || result.FinalText is not null || result.TimedOut || result.ConfigError is not null
            || cancellationToken.IsCancellationRequested)
            return result;

        var text = freshMessage is null ? ResumeFailedNotice : ResumeFailedCarriedOverNotice;
        chat.Messages.Add(ChatMessage.Notice(text));
        chat.SessionId = null;
        notice(text);
        return await runner.RunAsync(projectRoot, freshMessage ?? message, null, chat.Profile, onLine, cancellationToken);
    }

    public sealed record CommandParse(string? Title, string? Body, string? Error);

    [GeneratedRegex(@"^title\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TitlePrefix();

    /// <summary>
    /// The agent's Make this a command reply as title and body (chat.md#make-this-a-command step 3): the first
    /// non-empty line, stripped of leading '#', a 'Title:' prefix and surrounding quotes or '**',
    /// is the title; the rest, trimmed, is the body. No heuristic beyond that: a reply that opens
    /// with prose gets that prose as its title.
    /// </summary>
    public static CommandParse ParseCommand(string? finalText)
    {
        if (string.IsNullOrWhiteSpace(finalText))
            return new CommandParse(null, null, "the agent gave no reply");

        var lines = finalText.Replace("\r\n", "\n").Split('\n');
        var first = Array.FindIndex(lines, l => !string.IsNullOrWhiteSpace(l));
        var title = CleanTitle(lines[first]);
        var body = string.Join('\n', lines.Skip(first + 1)).Trim();

        if (title.Length == 0)
            return new CommandParse(null, null, "the agent's reply has no title");
        if (body.Length == 0)
            return new CommandParse(title, null, "the agent's reply has no body");
        return new CommandParse(title, body, null);
    }

    private static string CleanTitle(string line)
    {
        var t = line.Trim().TrimStart('#').Trim();
        string before;
        do
        {
            before = t;
            t = TitlePrefix().Replace(t, "").Trim();
            if (t.Length >= 4 && t.StartsWith("**") && t.EndsWith("**"))
                t = t[2..^2].Trim();
            if (t.Length >= 2 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\'') || (t[0] == '`' && t[^1] == '`')))
                t = t[1..^1].Trim();
        } while (t != before);
        return t;
    }
}

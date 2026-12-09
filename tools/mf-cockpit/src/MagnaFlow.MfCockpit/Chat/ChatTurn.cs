using System.Text.RegularExpressions;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// The chat's logic outside the endpoint lambdas (docs/specs/cockpit/chat.md): the resume
/// fallback of a message and the Make this a command prompt and parser.
/// </summary>
public static partial class ChatTurn
{
    public const string ResumeFailedNotice =
        "The earlier agent session could not be resumed; continuing in a fresh session.";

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
    /// </summary>
    public static async Task<ChatRunResult> RunWithResumeFallbackAsync(
        IChatRunner runner,
        string projectRoot,
        string message,
        ChatRecord chat,
        Action<string> notice,
        Action<string> onLine,
        CancellationToken cancellationToken)
    {
        var resumeId = chat.SessionId;
        var result = await runner.RunAsync(projectRoot, message, resumeId, onLine, cancellationToken);

        if (resumeId is null || result.FinalText is not null || result.TimedOut || result.ConfigError is not null
            || cancellationToken.IsCancellationRequested)
            return result;

        chat.Messages.Add(ChatMessage.Notice(ResumeFailedNotice));
        chat.SessionId = null;
        notice(ResumeFailedNotice);
        return await runner.RunAsync(projectRoot, message, null, onLine, cancellationToken);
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

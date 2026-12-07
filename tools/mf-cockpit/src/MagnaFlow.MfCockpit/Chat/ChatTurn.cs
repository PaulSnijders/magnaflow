using System.Text.RegularExpressions;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// The chat's logic outside the endpoint lambdas (docs/specs/cockpit/chat.md): the resume
/// fallback of a message and the Build this prompt and parser.
/// </summary>
public static partial class ChatTurn
{
    public const string ResumeFailedNotice =
        "The earlier agent session could not be resumed; continuing in a fresh session.";

    public const string ResumeFailedBuildError = "the agent session could not be resumed";

    /// <summary>The fixed prompt Build this resumes the chat's session with (chat.md#build-this
    /// step 2). Owned by the cockpit; the agent only writes text.</summary>
    public const string BuildPrompt =
        "Write a command for the conversation so far, for a worker that will implement it without " +
        "this chat. Answer with the command only, no preamble and no closing remark: the title alone " +
        "on the first line, then a blank line, then a body a worker can execute: what to change, why, " +
        "and when it is done.";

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

        if (resumeId is null || result.FinalText is not null || result.TimedOut || cancellationToken.IsCancellationRequested)
            return result;

        chat.Messages.Add(ChatMessage.Notice(ResumeFailedNotice));
        chat.SessionId = null;
        notice(ResumeFailedNotice);
        return await runner.RunAsync(projectRoot, message, null, onLine, cancellationToken);
    }

    public sealed record BuildParse(string? Title, string? Body, string? Error);

    [GeneratedRegex(@"^title\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TitlePrefix();

    /// <summary>
    /// The agent's Build this reply as title and body (chat.md#build-this step 3): the first
    /// non-empty line, stripped of leading '#', a 'Title:' prefix and surrounding quotes or '**',
    /// is the title; the rest, trimmed, is the body. No heuristic beyond that: a reply that opens
    /// with prose gets that prose as its title.
    /// </summary>
    public static BuildParse ParseBuild(string? finalText)
    {
        if (string.IsNullOrWhiteSpace(finalText))
            return new BuildParse(null, null, "the agent gave no reply");

        var lines = finalText.Replace("\r\n", "\n").Split('\n');
        var first = Array.FindIndex(lines, l => !string.IsNullOrWhiteSpace(l));
        var title = CleanTitle(lines[first]);
        var body = string.Join('\n', lines.Skip(first + 1)).Trim();

        if (title.Length == 0)
            return new BuildParse(null, null, "the agent's reply has no title");
        if (body.Length == 0)
            return new BuildParse(title, null, "the agent's reply has no body");
        return new BuildParse(title, body, null);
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

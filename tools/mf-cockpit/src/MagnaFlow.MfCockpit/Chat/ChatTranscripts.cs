namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// The agent's own copy of a chat (docs/specs/cockpit/chat.md#history). Claude Code keeps one
/// transcript per session, `&lt;config dir&gt;/projects/&lt;working directory, every character
/// that is not a letter or digit as '-'&gt;/&lt;sessionId&gt;.jsonl` (seen with 2.1.340), where the
/// config dir is CLAUDE_CONFIG_DIR or `~/.claude`. A chat's session can sit in the folder of the
/// project root or in that of the committed view, and one that was resumed from the other
/// directory stays where it began, so every folder is looked in instead of working out its name.
/// </summary>
public sealed class ChatTranscripts(string projectsDirectory)
{
    public static string DefaultProjectsDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var config = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
            : configured;
        return Path.Combine(config, "projects");
    }

    /// <summary>
    /// Removes the transcript of <paramref name="sessionId"/> (and the folder of the same name the
    /// agent may keep next to it). True when a transcript file was removed. Best effort: anything
    /// that goes wrong is false, never an exception. The id comes from the agent's output, so it
    /// only becomes a file name when it is a plain UUID.
    /// </summary>
    public bool TryRemove(string? sessionId)
    {
        if (!Guid.TryParseExact(sessionId, "D", out _))
            return false;
        var removed = false;
        try
        {
            if (!Directory.Exists(projectsDirectory))
                return false;
            foreach (var folder in Directory.EnumerateDirectories(projectsDirectory))
            {
                try
                {
                    var file = Path.Combine(folder, sessionId + ".jsonl");
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                        removed = true;
                    }
                    var side = Path.Combine(folder, sessionId!);
                    if (Directory.Exists(side))
                        Directory.Delete(side, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // This folder's copy stays; the next folder is still tried.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return removed;
    }
}

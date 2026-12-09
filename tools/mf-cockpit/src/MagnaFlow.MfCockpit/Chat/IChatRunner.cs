namespace MagnaFlow.MfCockpit.Chat;

/// <summary>ConfigError is set when the agent was not started at all: the project's `chat`
/// profile is written but unusable (docs/specs/cockpit/chat.md "Read-only by construction").</summary>
public sealed record ChatRunResult(int ExitCode, string? SessionId, string? FinalText, bool TimedOut, string? ConfigError = null)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;
}

/// <summary>
/// Spawns headless Claude Code for one chat message (ontwerp-v0.1.md "The chat"). The cockpit's
/// only knowledge of the agent: send a prompt, optionally resuming a session; stream raw output;
/// get back a session id. Swappable for a stub executable in tests, same FR-019 mechanism the
/// worker controller's IAgentRunner and mf-watch's worker.command use.
/// </summary>
public interface IChatRunner
{
    Task<ChatRunResult> RunAsync(
        string projectRoot,
        string message,
        string? resumeSessionId,
        Action<string> onRawOutputLine,
        CancellationToken cancellationToken = default);

    /// <summary>The same run under a named agent profile of the project (the chat's stored
    /// `profile`); null is the default, the `chat` profile when the project has one. A runner
    /// that knows no profiles runs as without one.</summary>
    Task<ChatRunResult> RunAsync(
        string projectRoot,
        string message,
        string? resumeSessionId,
        string? profile,
        Action<string> onRawOutputLine,
        CancellationToken cancellationToken = default) =>
        RunAsync(projectRoot, message, resumeSessionId, onRawOutputLine, cancellationToken);
}

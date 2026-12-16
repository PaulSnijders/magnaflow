using MagnaFlow.MfCockpit.Watch;

namespace MagnaFlow.MfCockpit.Actions;

public enum ActionRequestOutcome { Requested, UnknownAction, NoWatcher, AlreadyQueued, IoError }

/// <param name="Name">The action name as parsed from actions.yml (null when unknown).</param>
/// <param name="Error">The I/O message for <see cref="ActionRequestOutcome.IoError"/>.</param>
public sealed record ActionRequestResult(ActionRequestOutcome Outcome, string? Name, string? Error = null);

/// <summary>
/// Requesting a manual action run (docs/specs/concepts/actions.md): the cockpit executes nothing,
/// it writes `.magnaflow/actions/&lt;name&gt;.request` plus the wake file, and the project's watcher
/// runs it inside its poll. Shared by the Actions card's Run (project.md#actions) and the spec kit
/// card's Update all (index.md#kit). An action name becomes a file path, so it is only ever taken
/// from the parsed actions.yml, never as given.
/// </summary>
public static class ActionRequest
{
    public static async Task<ActionRequestResult> TryRequestAsync(string projectRoot, string action, IWatchControl watchControl)
    {
        var known = Known(projectRoot, action);
        if (known is null)
            return new ActionRequestResult(ActionRequestOutcome.UnknownAction, null);

        // Nothing would consume the request without a watcher; a pending one already asks.
        if (!await watchControl.IsRunningAsync(projectRoot))
            return new ActionRequestResult(ActionRequestOutcome.NoWatcher, known);
        if (ActionsFileLite.IsPending(projectRoot, known))
            return new ActionRequestResult(ActionRequestOutcome.AlreadyQueued, known);

        try
        {
            System.IO.Directory.CreateDirectory(ActionsFileLite.Directory(projectRoot));
            File.WriteAllText(ActionsFileLite.RequestPath(projectRoot, known), "");
            MfWatchWakeFile.Write(projectRoot);
            return new ActionRequestResult(ActionRequestOutcome.Requested, known);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ActionRequestResult(ActionRequestOutcome.IoError, known, ex.Message);
        }
    }

    /// <summary>The name exactly as it appears in a parsed actions.yml, or null; an invalid action
    /// is unknown here.</summary>
    public static string? Known(string projectRoot, string action)
    {
        var (actions, _) = ActionsFileLite.Load(projectRoot);
        return actions?.FirstOrDefault(a => a.Name == action && a.Error is null)?.Name;
    }
}

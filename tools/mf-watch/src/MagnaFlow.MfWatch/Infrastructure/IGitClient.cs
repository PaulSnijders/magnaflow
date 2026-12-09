namespace MagnaFlow.MfWatch.Infrastructure;

public class GitException(string message) : Exception(message);

/// <summary>A `git pull --rebase` stopped on a conflict. The rebase has already been aborted (the
/// tree is back where it was) by the time this is thrown; Files are what conflicted.</summary>
public sealed class GitConflictException(IReadOnlyList<string> files, string message) : GitException(message)
{
    public IReadOnlyList<string> Files { get; } = files;
}

public enum PushOutcome
{
    Pushed,
    /// <summary>The remote has commits this copy lacks ("fetch first" / "non-fast-forward") — the
    /// one push failure a rebase-pull can heal. Every other push failure throws.</summary>
    RejectedNonFastForward,
}

/// <summary>
/// mf-watch mostly needs pull/push (ontwerp-v0.1.md "Local vs remote"): the working copy,
/// branch, and remote are all whatever the human already set up on this machine — mf-watch does
/// not choose branches or remotes the way the worker controller does for work branches. The one
/// exception is branch follow (docs/specs/watch/mf-watch.md#branch-follow): the members at the
/// bottom, used only after a pull failed.
/// </summary>
public interface IGitClient
{
    Task<bool> IsAvailableAsync();

    /// <summary>`git pull --rebase` on the current branch: only local, unpushed commits are ever
    /// replayed (docs/prompts/0025). Returns true if HEAD moved (activity). Throws
    /// <see cref="GitConflictException"/> after aborting a rebase that stopped on a conflict, and
    /// <see cref="GitException"/> for any other failure.</summary>
    Task<bool> PullAsync();

    /// <summary>Plain `git push` — never forced.</summary>
    Task<PushOutcome> PushAsync();

    /// <summary>Local HEAD and upstream HEAD, as one comparable string — what "the same divergence
    /// persists" means for notify-once. Best effort: never throws.</summary>
    Task<string> SyncStateAsync();

    /// <summary>The commit at HEAD, or null when it cannot be read. Best effort: never throws.
    /// Read only around an actions step, to tell whether an action moved HEAD (activity).</summary>
    Task<string?> HeadAsync();

    /// <summary>The current branch's upstream: the remote and the branch name there
    /// (`branch.&lt;name&gt;.remote` and `.merge`). Null on a detached HEAD or without an upstream.</summary>
    Task<(string Remote, string Branch)?> UpstreamAsync();

    /// <summary>The branch names the remote has right now (`git ls-remote --heads`): the only test
    /// for "gone", never the pull's (localised) error text. Throws <see cref="GitException"/> when
    /// the remote cannot be asked.</summary>
    Task<IReadOnlyList<string>> RemoteBranchesAsync(string remote);

    /// <summary>`git status --porcelain` is empty.</summary>
    Task<bool> IsCleanAsync();

    /// <summary>Commits on HEAD that are on no remote-tracking ref of <paramref name="remote"/>.
    /// Never prunes first: after a squash merge the stale ref of the deleted branch is what proves
    /// the commits were pushed.</summary>
    Task<int> UnpushedCountAsync(string remote);

    /// <summary>`git fetch` the remote, then `git switch` to the branch (creating the tracking
    /// branch when there is no local one). Throws a <see cref="GitException"/> whose message is
    /// `git fetch failed: …` or `git switch failed: …` with git's stderr.</summary>
    Task SwitchToAsync(string remote, string branch);
}

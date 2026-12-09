namespace MagnaFlow.MfCockpit.Infrastructure;

public sealed record GitCommit(string Hash, string Author, string Date, string Message);

/// <summary>Ahead/Behind count against the upstream as last fetched (`rev-list --left-right
/// --count HEAD...@{u}`, local only); both null without an upstream. Both non-zero is the diverged
/// state the Git card offers Sync for (docs/prompts/0025).</summary>
public sealed record GitInfo(bool Available, string? Branch, bool Dirty, IReadOnlyList<GitCommit> Commits, IReadOnlyList<string> ChangedFiles,
    int? Ahead = null, int? Behind = null);

/// <summary>The exit code plus captured stdout+stderr of exactly one git invocation, handed back
/// rather than interpreted — write #8's `git pull --ff-only` (ontwerp-v0.5.md item 7) and write
/// #10's fetch/switch (docs/prompts/0014) all render inline on the card. A non-zero exit ("not
/// possible to fast-forward", "is not a commit and a branch cannot be created from it") is
/// information to show, not an error to swallow.</summary>
public sealed record GitCommandResult(int ExitCode, string Output, bool TimedOut)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;
}

/// <summary>One entry of the branch dropdown (write #10, docs/prompts/0014). Name is what you would
/// type after `git switch`: for a branch that exists only as `origin/&lt;name&gt;` here, that is the
/// short name — `git switch` creates the local tracking branch from it, which is exactly the worker
/// case. RemoteOnly is only there so the UI can say so.</summary>
/// <summary>Sync's outcome (docs/prompts/0025): Pull is the `git pull --rebase` itself; Conflicts is
/// non-empty when the rebase stopped and was aborted (the tree is back where it was); Push is the
/// `git push` that followed a successful pull, null when the pull failed or there is no remote.</summary>
public sealed record GitSyncResult(GitCommandResult Pull, IReadOnlyList<string> Conflicts, GitCommandResult? Push);

public sealed record GitBranch(string Name, bool RemoteOnly);

/// <summary>The working tree against HEAD (docs/specs/cockpit/changes.md#working-tree): every file
/// Commit all would commit, sorted by path. Available is false when git cannot list this folder;
/// Error then carries git's own words.</summary>
public sealed record GitChanges(bool Available, string? Branch, IReadOnlyList<GitChangedFile> Files, string? Error = null);

/// <summary>One file's raw unified diff plus the git call that produced it. A failed call is shown
/// in that file's row, never thrown.</summary>
public sealed record GitFileDiff(string Diff, GitCommandResult Result);

/// <summary>One commit: its head and the files it changed against its first parent.</summary>
public sealed record GitCommitDetail(string Hash, IReadOnlyList<string> Parents, string Author, string Date,
    string Subject, string Body, IReadOnlyList<GitChangedFile> Files);

/// <summary>Current is `git rev-parse --abbrev-ref HEAD` ("HEAD" on a detached head, which the
/// cockpit never creates); Branches is empty when git isn't available, which fails the checkout
/// whitelist closed.</summary>
public sealed record GitBranches(string? Current, IReadOnlyList<GitBranch> Branches);

/// <summary>
/// Read-only git info (branch/dirty/log — ontwerp-v0.1.md "What it shows") plus the cockpit's own
/// writes' immediate follow-up commit (ontwerp-v0.1.md "Invariant: buttons, not an actor" —
/// "every write is committed immediately"). No branch/remote decisions ever, unlike the worker
/// controller — same restraint as mf-watch's own IGitClient: which branch the working copy is on
/// is a human's choice, and write #10 only carries that choice out, it never picks one.
/// </summary>
public interface IGitClient
{
    Task<GitInfo> GetInfoAsync(string projectRoot, int logCount = 10);

    /// <summary>The checked-out HEAD sha (`git rev-parse HEAD`), one local spawn — what the stable
    /// row's Behind compares with (docs/specs/cockpit/project.md#run). Never throws: any failure is
    /// null, and null means no Behind mark rather than an error on the card.</summary>
    Task<string?> GetHeadShaAsync(string projectRoot);

    /// <summary>`git check-ignore -q` on one path: whether git ignores it (the Actions card warns
    /// that an ignored actions.yml never travels). Never throws: a question git cannot answer (no
    /// repo, no git) is false, so no warning rather than a broken card.</summary>
    Task<bool> IsIgnoredAsync(string projectRoot, string relativePath);

    /// <summary>Stages exactly one file and commits it. Throws GitException on failure — callers
    /// decide whether that should surface as a 500 (the draft file itself still exists on disk;
    /// only the commit failed).</summary>
    Task CommitFileAsync(string projectRoot, string relativePath, string message);

    /// <summary>Write #4: "commit all" — the same `git add -A &amp;&amp; git commit -m "..."` a human
    /// would type by hand over whatever is currently pending, hand-edits included. Returns false
    /// (no-op) when nothing was pending; throws GitException on failure.</summary>
    Task<bool> CommitAllAsync(string projectRoot, string message);

    /// <summary>Write #4's second half: exactly `git push` right after a successful commit-all.
    /// Returns null when the repo has no remote at all (a local-only project — nothing to push to,
    /// not an error). Never throws for a git-level failure: the commit already happened, so a
    /// rejected push ("no upstream", "fetch first") is rendered inline, not swallowed.</summary>
    Task<GitCommandResult?> PushAsync(string projectRoot);

    /// <summary>Write #8: exactly `git pull --ff-only`, nothing else — no merge, rebase, stash or
    /// autocommit (ontwerp-v0.5.md item 7). Never throws for a git-level failure: the caller renders
    /// the exit code and captured output inline, so "not possible to fast-forward" is shown, not
    /// swallowed. The endpoint enforces the dirty-tree and running-command guards before calling.</summary>
    Task<GitCommandResult> PullFastForwardAsync(string projectRoot);

    /// <summary>Sync (docs/prompts/0025): `git pull --rebase`, then `git push` — for a working copy
    /// that is both ahead of and behind its upstream, which `--ff-only` refuses. Only local,
    /// unpushed commits are replayed; never a merge commit, never a force-push. A rebase that stops
    /// on a conflict is aborted (`git rebase --abort`) and its files reported. Never throws for a
    /// git-level failure; the endpoint enforces the same guards as the pull.</summary>
    Task<GitSyncResult> SyncRebaseAsync(string projectRoot);

    /// <summary>Write #10: exactly `git fetch --quiet`. The one network call in the branch flow, and
    /// therefore an explicit human action (the Git card's refresh control) — never on page load and
    /// never on opening the dropdown. Never throws: an offline worker's failure is rendered next to
    /// the (still perfectly usable) local list.</summary>
    Task<GitCommandResult> FetchAsync(string projectRoot);

    /// <summary>Write #10: local branches plus remote-tracking refs, `&lt;remote&gt;/HEAD` excluded and a
    /// local branch collapsed with its remote counterpart. Purely local — it reads refs already on
    /// disk, so it costs about what `rev-parse` does and is deliberately not cached; use
    /// <see cref="FetchAsync"/> first to see branches this copy has never heard of.</summary>
    Task<GitBranches> ListBranchesAsync(string projectRoot);

    /// <summary>Write #10: exactly `git switch &lt;branch&gt;` — not `git checkout`, because for a name
    /// that exists only as `origin/&lt;name&gt;` here `switch` creates the local tracking branch by
    /// itself (the worker case; a bare `checkout` would fail there), and because it cannot silently
    /// detach HEAD on a tag or a commit. Never throws: git's own refusal — an ambiguous name across
    /// several remotes, say — is passed back verbatim. The endpoint whitelists the branch against
    /// <see cref="ListBranchesAsync"/> and enforces the dirty-tree and running-command guards
    /// before calling.</summary>
    Task<GitCommandResult> SwitchAsync(string projectRoot, string branch);

    /// <summary>The changes page's list: `git status --porcelain=v1 -z --untracked-files=all
    /// --no-renames` plus `git diff HEAD --numstat -z --no-renames` for the counts. Local, never
    /// throws for a git-level failure.</summary>
    Task<GitChanges> GetChangesAsync(string projectRoot);

    /// <summary>`git diff HEAD` for exactly one path, taken literally (`--literal-pathspecs`, after
    /// `--`), never through an external diff tool. Never throws for a git-level failure.</summary>
    Task<GitFileDiff> GetWorkingDiffAsync(string projectRoot, string relativePath);

    /// <summary>Whether git itself lists exactly this path as untracked and not ignored (`git
    /// ls-files --others --exclude-standard`). This is the gate in front of the one disk read of
    /// the changes page: an ignored file (`.env`) is false. Any failure is false.</summary>
    Task<bool> IsUntrackedAsync(string projectRoot, string relativePath);

    /// <summary>`git rev-parse --verify --quiet &lt;sha&gt;^{commit}`: the full hash, or null when it
    /// is no commit here. The caller has validated <paramref name="sha"/> as hex.</summary>
    Task<string?> ResolveCommitAsync(string projectRoot, string sha);

    /// <summary>A commit's head and file list against its first parent (a root commit: every file
    /// added). <paramref name="hash"/> comes from <see cref="ResolveCommitAsync"/>. Null when git
    /// cannot show it.</summary>
    Task<GitCommitDetail?> GetCommitAsync(string projectRoot, string hash);

    /// <summary>`git show` of one path of one commit, against the first parent. Same rules as
    /// <see cref="GetWorkingDiffAsync"/>; never reads the working tree.</summary>
    Task<GitFileDiff> GetCommitDiffAsync(string projectRoot, string hash, string relativePath);
}

public sealed class GitException(string message) : Exception(message);

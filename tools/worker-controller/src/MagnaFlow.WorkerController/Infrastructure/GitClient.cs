namespace MagnaFlow.WorkerController.Infrastructure;

public sealed class GitException(string message) : Exception(message);

public interface IGitClient
{
    Task<bool> IsAvailableAsync();
    Task<bool> IsWorkingTreeCleanAsync();
    Task<string> GetCurrentBranchAsync();
    Task<string?> GetDefaultBranchAsync();
    Task<bool> BranchExistsAsync(string branch);
    Task CheckoutAsync(string branch);
    Task CreateBranchAsync(string branch, string fromBase);
    Task StagePathAsync(string relativePath);
    /// <summary>Takes the paths out of the index again (`git reset -q -- paths`); the working tree is untouched.</summary>
    Task UnstagePathsAsync(IReadOnlyList<string> relativePaths);
    /// <summary>
    /// Stages bookkeeping evidence: a path the project does not have, or deliberately ignores,
    /// is quietly skipped instead of failing the run. Any other git failure still throws.
    /// </summary>
    Task StageIfPresentAsync(string relativePath);
    Task StageAllExceptBookkeepingAsync();
    Task<bool> HasStagedChangesAsync();
    Task CommitAsync(string message);
    /// <summary>Commits only these paths (`git commit -- paths`), whatever else is staged.</summary>
    Task CommitPathsAsync(string message, IReadOnlyList<string> relativePaths);
    /// <summary>The repo-relative paths `git status --porcelain` reports (a rename: its new path);
    /// empty = clean tree.</summary>
    Task<IReadOnlyList<string>> GetDirtyPathsAsync();
    /// <summary>The commit SHA at HEAD.</summary>
    Task<string> GetHeadCommitAsync();
    /// <summary>True when the commit is reachable from a remote-tracking ref — rewriting it would mean a force-push.</summary>
    Task<bool> IsOnRemoteTrackingRefAsync(string commit);
    /// <summary>Replaces HEAD with a commit of everything currently staged, under a new message.</summary>
    Task AmendCommitAsync(string message);
    /// <summary>The remote to push to ("origin" if present, else the first configured remote), or null if none.</summary>
    Task<string?> GetRemoteAsync();
    Task PushAsync(string remote, string branch);
    /// <summary>
    /// Every repo-relative path that differs between <paramref name="startCommit"/> and the
    /// working tree: commits since then, staged and unstaged changes, and untracked files that
    /// are not ignored. A rename counts as both its old and its new path. Sorted, distinct.
    /// </summary>
    Task<IReadOnlyList<string>> GetTouchedPathsAsync(string startCommit);
}

/// <summary>
/// Thin git orchestration via the git CLI (constitution V: orchestrate existing tools).
/// All commands run in the target project root.
/// </summary>
public sealed class GitClient(IProcessRunner processRunner, string projectRoot) : IGitClient
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(2);

    public async Task<bool> IsAvailableAsync() =>
        (await TryGitAsync("--version")).Succeeded;

    /// <summary>
    /// A worker's state.yml is never "a change in the tree": it is machine-local by nature, also in
    /// a project that still tracks `.magnaflow/` (evidence-layout.md#state-yml). Without this an
    /// in-flight or leftover one would make the tree dirty there, for the next run and for
    /// `recover`. Everywhere else `.magnaflow/*` is ignored and the pathspec changes nothing.
    /// </summary>
    private static readonly string[] ExceptRunState = ["--", ".", ":(exclude,glob).magnaflow/*/state.yml"];

    public async Task<bool> IsWorkingTreeCleanAsync() =>
        (await GitAsync(["status", "--porcelain", .. ExceptRunState])).Trim().Length == 0;

    public async Task<string> GetCurrentBranchAsync()
    {
        var branch = (await GitAsync("branch", "--show-current")).Trim();
        if (branch.Length == 0)
            throw new GitException("not on a branch (detached HEAD?) — check out a branch first");
        return branch;
    }

    public async Task<string?> GetDefaultBranchAsync()
    {
        var originHead = await TryGitAsync("symbolic-ref", "--short", "refs/remotes/origin/HEAD");
        if (originHead.Succeeded)
        {
            var name = originHead.StdOut.Trim();
            var slash = name.IndexOf('/');
            if (slash >= 0) name = name[(slash + 1)..];
            if (name.Length > 0) return name;
        }
        // Local-first repos usually have no origin: fall back to conventional names.
        if (await BranchExistsAsync("main")) return "main";
        if (await BranchExistsAsync("master")) return "master";
        return null;
    }

    public async Task<bool> BranchExistsAsync(string branch) =>
        (await TryGitAsync("rev-parse", "--verify", "--quiet", $"refs/heads/{branch}")).Succeeded;

    public async Task CheckoutAsync(string branch) =>
        await GitAsync("checkout", "--quiet", branch);

    public async Task CreateBranchAsync(string branch, string fromBase) =>
        await GitAsync("checkout", "--quiet", "-b", branch, fromBase);

    public async Task StagePathAsync(string relativePath) =>
        await GitAsync("add", "--", relativePath.Replace('\\', '/'));

    public async Task UnstagePathsAsync(IReadOnlyList<string> relativePaths) =>
        await GitAsync(["reset", "-q", "--", .. relativePaths.Select(p => p.Replace('\\', '/'))]);

    /// <summary>
    /// The two ways `git add` refuses a bookkeeping path are both the project's business, not a
    /// broken repo: the evidence folder was never written (exit 128, "pathspec did not match any
    /// files"), or the project ignores .magnaflow/ (exit 1, "the following paths are ignored").
    /// Neither may cost the run its terminal commit, so both are checked up front and skipped.
    /// Everything else still throws through GitAsync.
    /// </summary>
    public async Task StageIfPresentAsync(string relativePath)
    {
        var path = relativePath.Replace('\\', '/');
        var absolute = Path.Combine(projectRoot, path);
        if (!File.Exists(absolute) && !Directory.Exists(absolute))
            return;
        // check-ignore: exit 0 = ignored, 1 = not ignored; anything else is a question we could
        // not ask, and then `git add` itself is the better judge.
        if ((await TryGitAsync("check-ignore", "-q", "--", path)).ExitCode == 0)
            return;
        // Never a run's state.yml: it describes a process on this machine, not the run's result.
        if (Directory.Exists(absolute))
            await GitAsync("add", "--", path, $":(exclude){path.TrimEnd('/')}/state.yml");
        else
            await GitAsync("add", "--", path);
    }

    public async Task StageAllExceptBookkeepingAsync() =>
        await GitAsync("add", "-A", "--", ".", ":(exclude).magnaflow", ":(exclude)docs/prompts");

    public async Task<bool> HasStagedChangesAsync() =>
        !(await TryGitAsync("diff", "--cached", "--quiet")).Succeeded; // exit 1 = staged changes exist

    public async Task CommitAsync(string message) =>
        await GitAsync("commit", "--quiet", "-m", message);

    public async Task CommitPathsAsync(string message, IReadOnlyList<string> relativePaths) =>
        await GitAsync(["commit", "--quiet", "-m", message, "--", .. relativePaths.Select(p => p.Replace('\\', '/'))]);

    public async Task<IReadOnlyList<string>> GetDirtyPathsAsync() =>
        (await GitAsync(["-c", "core.quotePath=false", "status", "--porcelain", .. ExceptRunState]))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 3)
            .Select(line => line[3..])
            .Select(path => path.Contains(" -> ") ? path[(path.IndexOf(" -> ", StringComparison.Ordinal) + 4)..] : path)
            .Select(Unquote)
            .ToList();

    public async Task<string> GetHeadCommitAsync() =>
        (await GitAsync("rev-parse", "HEAD")).Trim();

    public async Task<bool> IsOnRemoteTrackingRefAsync(string commit)
    {
        var contains = await TryGitAsync("branch", "--remotes", "--contains", commit);
        // A question we cannot answer counts as "yes": the only thing riding on it is an amend.
        return !contains.Succeeded || contains.StdOut.Trim().Length > 0;
    }

    public async Task AmendCommitAsync(string message) =>
        await GitAsync("commit", "--quiet", "--amend", "-m", message);

    public async Task<string?> GetRemoteAsync()
    {
        var remotes = (await GitAsync("remote"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (remotes.Length == 0) return null;
        return remotes.Contains("origin") ? "origin" : remotes[0];
    }

    public async Task PushAsync(string remote, string branch) =>
        await GitAsync("push", "--quiet", "--set-upstream", remote, branch);

    public async Task<IReadOnlyList<string>> GetTouchedPathsAsync(string startCommit)
    {
        // --no-renames reports a rename as delete + add, so both paths count. Newline-separated,
        // not -z: NUL-separated output hangs the process runner's line reader. core.quotePath=false
        // keeps non-ASCII names verbatim; git still quotes a name with a control character, '"' or
        // '\\' — that rare name is unquoted best-effort below.
        var changed = await GitAsync("-c", "core.quotePath=false", "diff", "--name-only", "--no-renames", startCommit, "--");
        var untracked = await GitAsync("-c", "core.quotePath=false", "ls-files", "--others", "--exclude-standard");
        return (changed + "\n" + untracked)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Unquote(line.TrimEnd('\r')))
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static string Unquote(string path) =>
        path.Length >= 2 && path[0] == '"' && path[^1] == '"'
            ? path[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\")
            : path;

    private async Task<string> GitAsync(params string[] args)
    {
        var result = await TryGitAsync(args);
        if (!result.Succeeded)
            throw new GitException($"git {string.Join(' ', args)} failed (exit {result.ExitCode}): {result.StdErr.Trim()}");
        return result.StdOut;
    }

    private Task<ProcessResult> TryGitAsync(params string[] args) =>
        processRunner.RunExecutableAsync("git", args, projectRoot, timeout: GitTimeout);
}

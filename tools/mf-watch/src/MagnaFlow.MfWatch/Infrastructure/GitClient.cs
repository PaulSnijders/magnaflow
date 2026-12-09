namespace MagnaFlow.MfWatch.Infrastructure;

/// <summary>Thin git orchestration via the git CLI, same style as MagnaFlow.WorkerController.Infrastructure.GitClient.</summary>
public sealed class GitClient(IProcessRunner processRunner, string projectRoot) : IGitClient
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(2);

    public async Task<bool> IsAvailableAsync() =>
        (await TryGitAsync("--version")).Succeeded;

    public async Task<bool> PullAsync()
    {
        var before = await RevParseHeadAsync();

        // --rebase explicitly, so the repo's own pull.rebase setting does not matter: a bare pull
        // refuses a diverged branch (docs/prompts/0025), a rebase replays only the commits that are
        // not on the remote yet. Nothing on the remote is ever rewritten.
        var pull = await TryGitAsync("pull", "--rebase", "--quiet");
        if (!pull.Succeeded)
        {
            if (await RebaseInProgressAsync())
            {
                var conflicts = await TryGitAsync("diff", "--name-only", "--diff-filter=U");
                var files = conflicts.StdOut.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var abort = await TryGitAsync("rebase", "--abort");
                if (!abort.Succeeded)
                    throw new GitException($"git pull --rebase stopped on a conflict and git rebase --abort failed (exit {abort.ExitCode}): {abort.StdErr.Trim()}");
                throw new GitConflictException(files,
                    $"git pull --rebase stopped on a conflict in {string.Join(", ", files)}; rebase aborted, tree unchanged");
            }
            throw new GitException($"git pull --rebase --quiet failed (exit {pull.ExitCode}): {pull.StdErr.Trim()}");
        }

        var after = await RevParseHeadAsync();
        return before != after;
    }

    public async Task<PushOutcome> PushAsync()
    {
        var result = await TryGitAsync("push", "--quiet");
        if (result.Succeeded)
            return PushOutcome.Pushed;

        // "! [rejected] main -> main (fetch first)" / "(non-fast-forward)". A hook's
        // "[remote rejected]" is not this and stays a plain failure.
        var output = result.StdErr + result.StdOut;
        if (output.Contains("[rejected]") && (output.Contains("(fetch first)") || output.Contains("(non-fast-forward)")))
            return PushOutcome.RejectedNonFastForward;

        throw new GitException($"git push --quiet failed (exit {result.ExitCode}): {result.StdErr.Trim()}");
    }

    public async Task<string> SyncStateAsync()
    {
        var local = await TryGitAsync("rev-parse", "HEAD");
        var remote = await TryGitAsync("rev-parse", "@{u}");
        return $"{(local.Succeeded ? local.StdOut.Trim() : "?")}..{(remote.Succeeded ? remote.StdOut.Trim() : "?")}";
    }

    public async Task<string?> HeadAsync()
    {
        try
        {
            var head = await TryGitAsync("rev-parse", "HEAD");
            return head.Succeeded ? head.StdOut.Trim() : null;
        }
        catch (Exception)
        {
            return null; // git missing altogether: no way to tell, so no activity
        }
    }

    public async Task<(string Remote, string Branch)?> UpstreamAsync()
    {
        var head = await TryGitAsync("symbolic-ref", "--short", "HEAD");
        var branch = head.StdOut.Trim();
        if (!head.Succeeded || branch.Length == 0)
            return null; // detached HEAD

        var remote = await TryGitAsync("config", "--get", $"branch.{branch}.remote");
        var merge = await TryGitAsync("config", "--get", $"branch.{branch}.merge");
        const string heads = "refs/heads/";
        var mergeRef = merge.StdOut.Trim();
        if (!remote.Succeeded || !merge.Succeeded || remote.StdOut.Trim().Length == 0 ||
            !mergeRef.StartsWith(heads, StringComparison.Ordinal) || mergeRef.Length == heads.Length)
            return null;
        return (remote.StdOut.Trim(), mergeRef[heads.Length..]);
    }

    public async Task<IReadOnlyList<string>> RemoteBranchesAsync(string remote)
    {
        const string heads = "refs/heads/";
        var output = await GitAsync("ls-remote", "--heads", remote);
        return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 2))
            .Where(parts => parts.Length == 2 && parts[1].StartsWith(heads, StringComparison.Ordinal))
            .Select(parts => parts[1][heads.Length..])
            .ToList();
    }

    public async Task<bool> IsCleanAsync() =>
        (await GitAsync("status", "--porcelain")).Trim().Length == 0;

    public async Task<int> UnpushedCountAsync(string remote)
    {
        var output = (await GitAsync("rev-list", "--count", "HEAD", "--not", $"--remotes={remote}")).Trim();
        return int.TryParse(output, out var count)
            ? count
            : throw new GitException($"git rev-list --count gave '{output}'");
    }

    public async Task SwitchToAsync(string remote, string branch)
    {
        var fetch = await TryGitAsync("fetch", "--quiet", remote);
        if (!fetch.Succeeded)
            throw new GitException($"git fetch failed: {fetch.StdErr.Trim()}");
        // switch, not checkout: it creates the tracking branch from <remote>/<branch> and cannot
        // detach HEAD. An existing local branch of that name is simply switched to.
        var result = await TryGitAsync("switch", branch);
        if (!result.Succeeded)
            throw new GitException($"git switch failed: {result.StdErr.Trim()}");
    }

    private async Task<bool> RebaseInProgressAsync()
    {
        foreach (var dir in new[] { "rebase-merge", "rebase-apply" })
        {
            var path = await TryGitAsync("rev-parse", "--git-path", dir);
            if (!path.Succeeded)
                continue;
            var full = Path.Combine(projectRoot, path.StdOut.Trim());
            if (Directory.Exists(full))
                return true;
        }
        return false;
    }

    private async Task<string> RevParseHeadAsync() =>
        (await GitAsync("rev-parse", "HEAD")).Trim();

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

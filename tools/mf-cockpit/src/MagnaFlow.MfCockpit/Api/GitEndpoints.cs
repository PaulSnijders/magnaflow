using MagnaFlow.MfCockpit.Config;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;

namespace MagnaFlow.MfCockpit.Api;

/// <summary>Git info (slow half of the old GET /api/projects — branch/dirty/commits/default-
/// commit-message, at least one `git` subprocess spawn) and write #4, "commit all"
/// (ontwerp-v0.1.md "Invariant"): the git commit/push-of-hand-edits action button the v0.1 design
/// doc anticipated but deferred. Literally `git add -A &amp;&amp; git commit -m "..." &amp;&amp; git push` over
/// whatever is currently pending; the cockpit never decides what that is.</summary>
public static partial class GitEndpoints
{
    public static void MapGitApi(this IEndpointRouteBuilder app)
    {
        // Three `git` subprocesses per call, and every open page re-reads it on every SSE event —
        // so the result is memoized per project for a few seconds (docs/prompts/0010). The writes
        // below invalidate their own project immediately, so a button's own refresh is never stale.
        app.MapGet("/api/projects/{name}/git", async (string name, ProjectRegistry registry, IGitClient git,
            TtlCache<ProjectGitInfoDto> cache) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.Ok(new ProjectGitInfoDto(false, null, false, [], null));

            var dto = await cache.GetOrAddAsync(project.Name, async () =>
            {
                var info = await git.GetInfoAsync(project.Path);
                var defaultMessage = GitCommitMessageSuggester.SuggestDefault(info.ChangedFiles);
                return new ProjectGitInfoDto(info.Available, info.Branch, info.Dirty, info.Commits, defaultMessage, info.Ahead, info.Behind);
            });
            return Results.Ok(dto);
        });

        app.MapPost("/api/projects/{name}/git/commit-all", async (string name, CommitAllRequest request, ProjectRegistry registry, IGitClient git,
            TtlCache<ProjectGitInfoDto> cache) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (string.IsNullOrWhiteSpace(request.Message))
                return Results.BadRequest(new { error = "message is required" });
            // Asked, not refused (project.md#git): the page answers this 409 with a dialog and
            // posts again with confirmRunning.
            if (!request.ConfirmRunning && ProjectResolver.HasRunningCommand(project))
                return Results.Conflict(new
                {
                    error = "a command is currently running — committing now includes whatever the agent has changed so far",
                    running = true,
                });

            try
            {
                var committed = await git.CommitAllAsync(project.Path, request.Message.Trim());
                cache.Invalidate(project.Name); // the tree is clean now — the page's own refresh must see that
                if (!committed)
                    return Results.Ok(new CommitAllResponse(false));

                // Commit, then push. A failed push is still a 200: the commit stands, and git's own
                // refusal is what the card shows.
                var push = await git.PushAsync(project.Path);
                return Results.Ok(new CommitAllResponse(true, push is null
                    ? null
                    : new GitPullResponse(push.Succeeded, push.ExitCode, push.Output, push.TimedOut)));
            }
            catch (GitException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Write #8: exactly `git pull --ff-only` (ontwerp-v0.5.md item 7). Guards first — refuse
        // mid-run (409, same reason remove-project does), refuse a dirty tree (point at "commit
        // all", the worker's own dirty-tree reasoning) — then pull and pass the exit code + output
        // straight back for inline rendering. On success the lane files change on disk, so the
        // existing FileSystemWatcher/SSE refreshes the page.
        app.MapPost("/api/projects/{name}/git/pull", async (string name, ProjectRegistry registry, IGitClient git,
            TtlCache<ProjectGitInfoDto> cache) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });
            if (ProjectResolver.HasRunningCommand(project))
                return Results.Conflict(new { error = "a command is currently running — pull would disrupt the live run; wait until it finishes" });

            // Deliberately uncached: this is the guard that decides whether to touch the tree at
            // all, and a few-seconds-old "clean" is not good enough to act on.
            var info = await git.GetInfoAsync(project.Path);
            if (!info.Available)
                return Results.BadRequest(new { error = "git is not available for this project" });
            if (info.Dirty)
                return Results.Conflict(new { error = "the working tree is dirty — commit or discard your changes first (use \"Commit all\"), then pull" });

            var result = await git.PullFastForwardAsync(project.Path);
            cache.Invalidate(project.Name); // new commits (or none) — either way the card refetches for real
            return Results.Ok(new GitPullResponse(result.Succeeded, result.ExitCode, result.Output, result.TimedOut));
        });

        // Sync (docs/prompts/0025): `git pull --rebase`, then `git push` — what the Pull button
        // becomes when the copy is both ahead of and behind its upstream, which --ff-only refuses.
        // Guards identical to the pull's, in the same order and for the same reasons. A rebase
        // that stops on a conflict is aborted by the client, so the tree is left as it was; the
        // files and git's own output come back for inline rendering.
        app.MapPost("/api/projects/{name}/git/sync", async (string name, ProjectRegistry registry, IGitClient git,
            TtlCache<ProjectGitInfoDto> cache) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });
            if (ProjectResolver.HasRunningCommand(project))
                return Results.Conflict(new { error = "a command is currently running — sync would rewrite the tree under the live run; wait until it finishes" });

            var info = await git.GetInfoAsync(project.Path);
            if (!info.Available)
                return Results.BadRequest(new { error = "git is not available for this project" });
            if (info.Dirty)
                return Results.Conflict(new { error = "the working tree is dirty — commit or discard your changes first (use \"Commit all\"), then sync" });

            var result = await git.SyncRebaseAsync(project.Path);
            cache.Invalidate(project.Name);
            var pull = result.Pull;
            return Results.Ok(new GitSyncResponse(pull.Succeeded, pull.ExitCode, pull.Output, pull.TimedOut, result.Conflicts,
                result.Push is null ? null : new GitPullResponse(result.Push.Succeeded, result.Push.ExitCode, result.Push.Output, result.Push.TimedOut)));
        });

        // Write #10, the read half (docs/prompts/0014): what the Git card's branch dropdown offers,
        // and the whitelist the checkout below validates against. Deliberately *not* in the TtlCache
        // — what 0010 made expensive was `git status --untracked-files=all` and `git log`, and this
        // is neither: one local ref read, about what `rev-parse` costs. ?fetch=true adds exactly one
        // `git fetch` in front of it, and that flag is the only thing in this flow that touches the
        // network — never on page load, never on opening the dropdown, only on the human pressing
        // the card's refresh control. On the Linux worker that is the difference between seeing a
        // branch another machine pushed and not seeing it at all.
        app.MapGet("/api/projects/{name}/git/branches", async (string name, bool? fetch, ProjectRegistry registry, IGitClient git) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });

            string? fetchError = null;
            if (fetch == true)
            {
                // A failed fetch is not a failed request: the local list below is still the truth
                // about this working copy, and "offline" is exactly what the card should say.
                var fetched = await git.FetchAsync(project.Path);
                if (!fetched.Succeeded)
                    fetchError = fetched.TimedOut
                        ? "git fetch timed out"
                        : (fetched.Output.Length > 0 ? fetched.Output : $"git fetch failed (exit {fetched.ExitCode})");
            }

            var branches = await git.ListBranchesAsync(project.Path);
            return Results.Ok(new GitBranchesResponse(branches.Current, branches.Branches, fetchError));
        });

        // Write #10, the write half: exactly `git switch <branch>`. Guards in the same order and for
        // the same reasons as the pull above — unknown project, then the branch whitelist, then
        // refuse mid-run (a checkout would swap the tree under the agent), then refuse a dirty tree
        // (pointing at "commit all"). The lane is *branch* state, not project state — bookkeeping
        // commits on the invoking branch — so this is the one control that moves a whole machine
        // from one fase to the next. On the desktop you would type it; on the Linux worker there is
        // no terminal in that flow, and this is the whole reason the button exists.
        app.MapPost("/api/projects/{name}/git/checkout", async (string name, GitCheckoutRequest request, ProjectRegistry registry, IGitClient git,
            TtlCache<ProjectGitInfoDto> cache) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });

            var branch = (request.Branch ?? string.Empty).Trim();
            // The list *is* the whitelist: no caller-supplied text ever reaches a git argument.
            // It also fails closed — a repo whose ref read failed offers nothing to switch to.
            var branches = await git.ListBranchesAsync(project.Path);
            if (!branches.Branches.Any(b => string.Equals(b.Name, branch, StringComparison.Ordinal)))
                return Results.BadRequest(new { error = $"unknown branch \"{branch}\" — refresh the branch list and try again" });

            if (ProjectResolver.HasRunningCommand(project))
                return Results.Conflict(new { error = "a command is currently running — switching branches would swap the tree under it; wait until it finishes" });

            // Deliberately uncached, exactly as the pull reads it: this is the guard that decides
            // whether to touch the tree at all, and a few-seconds-old "clean" is not good enough.
            var info = await git.GetInfoAsync(project.Path);
            if (!info.Available)
                return Results.BadRequest(new { error = "git is not available for this project" });
            if (info.Dirty)
                return Results.Conflict(new { error = "the working tree is dirty — commit or discard your changes first (use \"Commit all\"), then switch" });

            var result = await git.SwitchAsync(project.Path, branch);
            cache.Invalidate(project.Name); // a different branch means a different HEAD and log — never serve the old one
            return Results.Ok(new GitCheckoutResponse(result.Succeeded, result.ExitCode, result.Output, result.TimedOut, branch));
        });
        // ---- the changes page (docs/specs/cockpit/changes.md). None of these goes through the
        // TtlCache: the page is not on the SSE path and must show the tree as it is now. ----

        app.MapGet("/api/projects/{name}/git/changes", async (string name, ProjectRegistry registry, IGitClient git) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });

            var changes = await git.GetChangesAsync(project.Path);
            if (!changes.Available)
                return Results.Ok(new GitChangesResponse(false, null, 0, 0, 0, [], null, changes.Error));
            return Results.Ok(new GitChangesResponse(true, changes.Branch, changes.Files.Count,
                changes.Files.Sum(f => f.Added ?? 0), changes.Files.Sum(f => f.Deleted ?? 0),
                changes.Files.Take(MaxFiles).ToList(),
                GitCommitMessageSuggester.SuggestDefault(changes.Files.Select(f => f.Path).ToList())));
        });

        app.MapGet("/api/projects/{name}/git/changes/diff", async (string name, string? path, ProjectRegistry registry, IGitClient git) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });
            var full = string.IsNullOrEmpty(path) ? null : PathGuard.ResolveInside(project.Path, path);
            // The root itself ("." or "a/..") is no file: as a pathspec it would diff the whole tree.
            if (full is null || path is null || full == PathGuard.ResolveInside(project.Path, null))
                return Results.BadRequest(new { error = "path must be a relative path inside the project" });

            // The security boundary of this page: the disk is read only for a path git itself lists
            // as untracked and not ignored. Without this gate the endpoint would serve any file
            // under the project root, .env included. Never read from disk on any other condition.
            if (await git.IsUntrackedAsync(project.Path, path))
                return Results.Ok(ReadUntracked(full));

            return Results.Ok(ToDiffResponse(await git.GetWorkingDiffAsync(project.Path, path)));
        });

        app.MapGet("/api/projects/{name}/git/commits/{sha}", async (string name, string sha, ProjectRegistry registry, IGitClient git) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });

            var hash = await ResolveAsync(git, project.Path, sha);
            var commit = hash is null ? null : await git.GetCommitAsync(project.Path, hash);
            if (commit is null)
                return Results.NotFound(new { error = NoSuchCommit });
            return Results.Ok(new GitCommitResponse(commit.Hash, commit.Parents, commit.Author, commit.Date,
                commit.Subject, commit.Body, commit.Files.Count,
                commit.Files.Sum(f => f.Added ?? 0), commit.Files.Sum(f => f.Deleted ?? 0),
                commit.Files.Take(MaxFiles).ToList()));
        });

        // No disk read on this route, ever: git answers from its object store.
        app.MapGet("/api/projects/{name}/git/commits/{sha}/diff", async (string name, string sha, string? path, ProjectRegistry registry, IGitClient git) =>
        {
            var project = ProjectResolver.Find(registry, name);
            if (project is null)
                return Results.NotFound();
            if (!Directory.Exists(project.Path))
                return Results.BadRequest(new { error = "project path is missing on disk" });

            var hash = await ResolveAsync(git, project.Path, sha);
            if (hash is null)
                return Results.NotFound(new { error = NoSuchCommit });
            if (string.IsNullOrEmpty(path) || PathGuard.ResolveInside(project.Path, path) is null)
                return Results.BadRequest(new { error = "path must be a relative path inside the project" });

            return Results.Ok(ToDiffResponse(await git.GetCommitDiffAsync(project.Path, hash, path)));
        });
    }

    private const int MaxFiles = 500;
    private const long MaxUntrackedBytes = 1024 * 1024;
    private const int BinaryProbeBytes = 8000;
    private const string NoSuchCommit = "no such commit";

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-fA-F]{7,64}$")]
    private static partial System.Text.RegularExpressions.Regex HexSha();

    /// <summary>`sha` is validated as hex and resolved to a commit before it reaches any other git
    /// command, so `HEAD`, a branch name or `--help` never does.</summary>
    private static async Task<string?> ResolveAsync(IGitClient git, string projectRoot, string sha) =>
        HexSha().IsMatch(sha) ? await git.ResolveCommitAsync(projectRoot, sha) : null;

    private static GitDiffResponse ToDiffResponse(GitFileDiff diff)
    {
        if (!diff.Result.Succeeded)
        {
            var r = diff.Result;
            return new GitDiffResponse([], 0, false,
                Error: $"git exit {r.ExitCode}{(r.TimedOut ? " (timed out)" : "")} — {(r.Output.Length > 0 ? r.Output : "(no output)")}");
        }
        var parsed = GitDiffParser.Parse(diff.Diff);
        return new GitDiffResponse(parsed.Lines, parsed.Total, parsed.Truncated);
    }

    /// <summary>An untracked file has no diff in git: its content as added lines. Only called behind
    /// the ls-files gate. A symbolic link is never followed, since its target may lie outside the
    /// project.</summary>
    private static GitDiffResponse ReadUntracked(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (info.LinkTarget is not null)
                return new GitDiffResponse([], 0, false, Note: "symbolic link, not shown");
            if (!info.Exists)
                return new GitDiffResponse([], 0, false,
                    Note: Directory.Exists(fullPath) ? "not a regular file (a folder, such as a nested repository)" : "not a regular file");
            if (info.Length > MaxUntrackedBytes)
                return new GitDiffResponse([], 0, false, Note: $"{info.Length} bytes, too large to show");

            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.AsSpan(0, Math.Min(bytes.Length, BinaryProbeBytes)).Contains((byte)0))
                return new GitDiffResponse([], 0, false, Note: $"binary file, {bytes.Length} bytes");
            if (bytes.Length == 0)
                return new GitDiffResponse([], 0, false, Note: "empty file");

            using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var parsed = GitDiffParser.FromAddedText(reader.ReadToEnd());
            return new GitDiffResponse(parsed.Lines, parsed.Total, parsed.Truncated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new GitDiffResponse([], 0, false, Error: ex.Message);
        }
    }
}

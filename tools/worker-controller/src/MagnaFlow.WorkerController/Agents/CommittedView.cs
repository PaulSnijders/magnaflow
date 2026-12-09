using MagnaFlow.WorkerController.Infrastructure;

namespace MagnaFlow.WorkerController.Agents;

/// <summary>
/// The committed view of a project (docs/specs/concepts/agent-profiles.md "The committed view"):
/// `.magnaflow/committed/`, a detached git worktree that holds exactly the files tracked at the
/// project's HEAD. An agent under a profile with `files: committed` starts there, so the project
/// root with its untracked and ignored files is outside what `--restricted` lets it read.
/// A worktree and not an export: it has its own `.git` pointer file, so the agent's search does
/// not inherit the project's `.gitignore` (which ignores `.magnaflow/*`), and it shares the
/// object store, so nothing is copied but the files themselves.
/// This file is duplicated in mf-worker and mf-cockpit, identical apart from the namespaces, like
/// AgentProfiles.cs: there is no shared library between the tools.
/// </summary>
public static class CommittedView
{
    /// <summary>The view, relative to the project root, with forward slashes.</summary>
    public const string RelativePath = ".magnaflow/committed";

    public static readonly TimeSpan LockWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(5);

    // No hook of the project runs for the view, and git does not explain a detached HEAD.
    private static readonly string[] Quiet = ["-c", "core.hooksPath=/dev/null", "-c", "advice.detachedHead=false"];

    public static string PathFor(string projectRoot) =>
        Path.Combine(Path.GetFullPath(projectRoot), ".magnaflow", "committed");

    private static string LockPath(string projectRoot) =>
        Path.Combine(Path.GetFullPath(projectRoot), ".magnaflow", "committed.lock");

    /// <summary>
    /// Brings the view to the project's HEAD: creates it when it is missing or broken, moves it
    /// when it is on another commit, and does nothing more than read two commit ids when it is
    /// already there. Serialized per project across processes by a lock file next to the view.
    /// Returns the view's path, or the reason it could not be prepared; the caller then starts no
    /// agent. It never checks out a branch and never touches the project's own tree, index,
    /// branches or stash.
    /// </summary>
    public static async Task<(string? Path, string? Error)> PrepareAsync(
        IProcessRunner processes, string projectRoot, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(projectRoot);
        var view = PathFor(root);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(view)!);
            using var held = await AcquireLockAsync(LockPath(root), cancellationToken);
            if (held is null)
                return (null, "another process is still preparing them");

            var (head, headError) = await HeadAsync(processes, root, cancellationToken);
            if (head is null)
                return (null, headError);

            // A view whose `.git` pointer is gone or broken makes git answer for the project
            // around it; HeadAsync tells the two apart by the prefix.
            var viewHead = File.Exists(Path.Combine(view, ".git"))
                ? (await HeadAsync(processes, view, cancellationToken)).Head
                : null;
            if (viewHead == head)
                return (view, null);

            // Not ignored would mean the view shows up in the builder's `git status`.
            var ignored = await GitAsync(processes, root, ["check-ignore", "-q", RelativePath], cancellationToken);
            if (ignored.ExitCode != 0)
                return (null, $"{RelativePath} is not ignored by git (add .magnaflow/* to .gitignore)");

            if (viewHead is not null)
            {
                var moved = await GitAsync(processes, view, [.. Quiet, "checkout", "--detach", "--force", head], cancellationToken);
                if (moved.ExitCode == 0)
                    moved = await GitAsync(processes, view, ["clean", "-ffdxq"], cancellationToken);
                if (moved.ExitCode == 0)
                    return (view, null);
                // Fall through: make the view anew.
            }

            if (Directory.Exists(view))
                DeleteDirectory(view);
            else if (File.Exists(view))
                File.Delete(view);
            await GitAsync(processes, root, ["worktree", "prune"], cancellationToken);
            var added = await GitAsync(processes, root, [.. Quiet, "worktree", "add", "--detach", "--force", view, head], cancellationToken);
            return added.ExitCode == 0 ? (view, null) : (null, $"git worktree add failed: {Reason(added)}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>The commit HEAD is on, for a directory that is the top of its own working tree.</summary>
    private static async Task<(string? Head, string? Error)> HeadAsync(IProcessRunner processes, string directory, CancellationToken cancellationToken)
    {
        var result = await GitAsync(processes, directory, ["rev-parse", "--show-prefix", "--verify", "HEAD^{commit}"], cancellationToken);
        if (result.ExitCode != 0)
            return (null, $"git rev-parse HEAD failed: {Reason(result)}");
        var lines = result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // At the top of a working tree the prefix is empty, so only the commit id is left.
        if (lines.Length != 1)
            return (null, "the directory is not the top of a git working tree");
        return (lines[0], null);
    }

    private static async Task<ProcessResult> GitAsync(IProcessRunner processes, string directory, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        try
        {
            return await processes.RunExecutableAsync("git", args, directory, timeout: GitTimeout, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ProcessResult(-1, "", $"git could not be started: {ex.Message}", false);
        }
    }

    private static string Reason(ProcessResult result)
    {
        if (result.TimedOut)
            return "timed out";
        var text = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return line ?? $"exit {result.ExitCode}";
    }

    /// <summary>An exclusive open of the lock file is the lock (other processes included); null
    /// when it stayed taken for <see cref="LockWait"/>.</summary>
    private static async Task<FileStream?> AcquireLockAsync(string path, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + LockWait;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100, cancellationToken);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    /// <summary>git marks object files read-only; on Windows those do not delete as they are.</summary>
    private static void DeleteDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.Delete(directory, recursive: true);
            return;
        }
        // Never through a link: a tracked link may point outside the view.
        var inside = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(directory, "*", inside))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Directory.Delete(directory, recursive: true);
    }
}

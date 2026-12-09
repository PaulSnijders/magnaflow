using MagnaFlow.WorkerController.Agents;
using MagnaFlow.WorkerController.Infrastructure;

namespace MagnaFlow.WorkerController.Tests;

/// <summary>
/// The committed view against the real git CLI (docs/specs/concepts/agent-profiles.md "The
/// committed view"): what is in it, that it follows HEAD, and that the project itself is left
/// exactly as it was.
/// </summary>
public class CommittedViewTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly CliWrapProcessRunner _processes = new();

    public CommittedViewTests()
    {
        Git("init", "--quiet", "--initial-branch=main");
        Git("config", "user.email", "test@example.com");
        Git("config", "user.name", "mf-tests");
        _project.WriteFile(".gitignore", ".magnaflow/*\n!.magnaflow/config.yml\nsettings.json\n.env\n");
        _project.WriteFile(".magnaflow/config.yml", "build:\n  command: b\n");
        _project.WriteFile("docs/a.md", "tracked");
        _project.WriteFile("old.txt", "goes away");
        Git("add", "-A");
        Git("commit", "--quiet", "-m", "init");
        _project.WriteFile(".env", "SECRET");
        _project.WriteFile("settings.json", "SECRET");
        _project.WriteFile(".magnaflow/chat/x.json", "SECRET");
    }

    public void Dispose() => _project.Dispose();

    private string Git(params string[] args)
    {
        var result = _processes.RunExecutableAsync("git", args, _project.Root, timeout: TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        Assert.True(result.Succeeded, $"git {string.Join(' ', args)}: {result.StdErr}");
        return result.StdOut.Trim();
    }

    private string View(params string[] parts) => Path.Combine([CommittedView.PathFor(_project.Root), .. parts]);

    private async Task<string> PrepareAsync()
    {
        var (path, error) = await CommittedView.PrepareAsync(_processes, _project.Root);
        Assert.Null(error);
        Assert.Equal(CommittedView.PathFor(_project.Root), path);
        return path!;
    }

    [Fact]
    public async Task The_view_holds_the_tracked_files_and_nothing_else()
    {
        await PrepareAsync();

        Assert.Equal("tracked", File.ReadAllText(View("docs", "a.md")));
        Assert.True(File.Exists(View(".magnaflow", "config.yml")));
        Assert.False(File.Exists(View(".env")));
        Assert.False(File.Exists(View("settings.json")));
        Assert.False(File.Exists(View(".magnaflow", "chat", "x.json")));
        // A pointer file, not a git directory with config and objects.
        Assert.True(File.Exists(View(".git")));
        Assert.False(Directory.Exists(View(".git")));
    }

    [Fact]
    public async Task The_project_is_the_same_before_and_after()
    {
        var before = (Git("status", "--porcelain"), Git("rev-parse", "--abbrev-ref", "HEAD"), Git("rev-parse", "HEAD"), Git("branch", "--list"), Git("stash", "list"));

        await PrepareAsync();
        _project.WriteFile("new.txt", "n");
        Git("add", "new.txt");
        Git("commit", "--quiet", "-m", "second");
        var head = Git("rev-parse", "HEAD");
        await PrepareAsync();

        Assert.Equal(before.Item1, Git("status", "--porcelain"));
        Assert.Equal("main", Git("rev-parse", "--abbrev-ref", "HEAD"));
        Assert.Equal(head, Git("rev-parse", "HEAD"));
        Assert.Equal(before.Item4, Git("branch", "--list"));
        Assert.Equal(before.Item5, Git("stash", "list"));
    }

    [Fact]
    public async Task A_new_commit_is_picked_up_and_a_deleted_file_is_gone()
    {
        await PrepareAsync();
        Assert.True(File.Exists(View("old.txt")));

        Git("rm", "--quiet", "old.txt");
        _project.WriteFile("docs/b.md", "new");
        Git("add", "-A");
        Git("commit", "--quiet", "-m", "second");
        await PrepareAsync();

        Assert.False(File.Exists(View("old.txt")));
        Assert.Equal("new", File.ReadAllText(View("docs", "b.md")));
        Assert.False(File.Exists(View(".env")));
    }

    [Fact]
    public async Task An_unchanged_head_only_reads_two_commit_ids()
    {
        await PrepareAsync();
        var counting = new CountingRunner(_processes);

        var (path, error) = await CommittedView.PrepareAsync(counting, _project.Root);

        Assert.Null(error);
        Assert.NotNull(path);
        Assert.Equal(2, counting.Calls.Count);
        Assert.All(counting.Calls, c => Assert.Equal("rev-parse", c[0]));
    }

    [Fact]
    public async Task A_broken_view_is_made_anew()
    {
        await PrepareAsync();
        File.Delete(View(".git"));
        File.WriteAllText(View("stray.txt"), "left behind");

        await PrepareAsync();

        Assert.True(File.Exists(View(".git")));
        Assert.False(File.Exists(View("stray.txt")));
        Assert.True(File.Exists(View("docs", "a.md")));
    }

    [Fact]
    public async Task Two_prepares_at_once_do_not_break_it()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => CommittedView.PrepareAsync(_processes, _project.Root))));

        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal("tracked", File.ReadAllText(View("docs", "a.md")));
        Assert.Equal(Git("rev-parse", "HEAD"), (await _processes.RunExecutableAsync("git", ["rev-parse", "HEAD"], View())).StdOut.Trim());
        Assert.Equal("", Git("status", "--porcelain", "--untracked-files=no"));
    }

    [Fact]
    public async Task Not_a_git_repository_gives_the_reason_and_no_view()
    {
        using var plain = new TempProject();

        var (path, error) = await CommittedView.PrepareAsync(_processes, plain.Root);

        Assert.Null(path);
        Assert.Contains("git rev-parse HEAD failed", error);
        Assert.False(Directory.Exists(CommittedView.PathFor(plain.Root)));
    }

    [Fact]
    public async Task A_view_that_git_does_not_ignore_is_refused()
    {
        _project.WriteFile(".gitignore", "settings.json\n.env\n.magnaflow/chat/\n");
        Git("add", ".gitignore");
        Git("commit", "--quiet", "-m", "no ignore");

        var (path, error) = await CommittedView.PrepareAsync(_processes, _project.Root);

        Assert.Null(path);
        Assert.Contains("is not ignored by git", error);
        Assert.False(Directory.Exists(CommittedView.PathFor(_project.Root)));
    }

    private sealed class CountingRunner(IProcessRunner inner) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<ProcessResult> RunExecutableAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory,
            Action<string>? onOutputLine = null, TimeSpan? timeout = null, string? standardInput = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(arguments);
            return inner.RunExecutableAsync(executable, arguments, workingDirectory, onOutputLine, timeout, standardInput, cancellationToken);
        }

        public Task<ProcessResult> RunShellAsync(string commandLine, string workingDirectory, Action<string>? onOutputLine = null,
            TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            inner.RunShellAsync(commandLine, workingDirectory, onOutputLine, timeout, cancellationToken);
    }
}

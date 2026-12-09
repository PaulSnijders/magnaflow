using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>GitClient's calls for the changes page against a real git in a temp repo
/// (docs/specs/cockpit/changes.md): the working-tree list and diffs, the untracked gate, and the
/// commit view of a normal, a root and a merge commit.</summary>
public class GitClientChangesTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly GitClient _git = new(new CliWrapProcessRunner(new FakeCockpitLog()));

    public void Dispose() => _project.Dispose();

    private string Head(string rev = "HEAD")
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = _project.Root,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("rev-parse");
        psi.ArgumentList.Add(rev);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var sha = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return sha;
    }

    private void Commit(string message)
    {
        TempProject.Git(_project.Root, "add", "-A");
        TempProject.Git(_project.Root, "commit", "-q", "-m", message);
    }

    [Fact]
    public async Task The_list_shows_every_changed_file_as_its_own_row()
    {
        _project.WriteFile("tracked.txt", "one\ntwo\nthree\n");
        _project.WriteFile("gone.txt", "bye\n");
        _project.InitGit();

        _project.WriteFile("tracked.txt", "one\nTWO\nthree\nfour\n");
        _project.WriteFile("staged.txt", "new\n");
        TempProject.Git(_project.Root, "add", "staged.txt");
        File.Delete(Path.Combine(_project.Root, "gone.txt"));
        _project.WriteFile("fresh/a.txt", "a\n");
        _project.WriteFile("fresh/b c.txt", "b\n");

        var changes = await _git.GetChangesAsync(_project.Root);

        Assert.True(changes.Available);
        Assert.Equal("main", changes.Branch);
        Assert.Equal(
        [
            new GitChangedFile("fresh/a.txt", "untracked", null, null, false),
            new GitChangedFile("fresh/b c.txt", "untracked", null, null, false),
            new GitChangedFile("gone.txt", "deleted", 0, 1, false),
            new GitChangedFile("staged.txt", "added", 1, 0, false),
            new GitChangedFile("tracked.txt", "modified", 2, 1, false),
        ], changes.Files);
    }

    [Fact]
    public async Task A_clean_tree_lists_nothing_and_a_non_repo_is_unavailable()
    {
        _project.InitGit();
        Assert.Empty((await _git.GetChangesAsync(_project.Root)).Files);

        using var plain = new TempProject();
        var changes = await _git.GetChangesAsync(plain.Root);
        Assert.False(changes.Available);
        Assert.False(string.IsNullOrEmpty(changes.Error));
    }

    [Fact]
    public async Task A_non_ascii_name_and_content_round_trip()
    {
        const string name = "docs/ünïcødé 日本語.md";
        _project.WriteFile(name, "héllo\n");
        _project.InitGit();
        _project.WriteFile(name, "héllo wörld ✓\n");
        _project.WriteFile("nieuw/café.txt", "x\n");

        var changes = await _git.GetChangesAsync(_project.Root);
        Assert.Equal(["docs/ünïcødé 日本語.md", "nieuw/café.txt"], changes.Files.Select(f => f.Path));

        var diff = await _git.GetWorkingDiffAsync(_project.Root, name);
        Assert.True(diff.Result.Succeeded, diff.Result.Output);
        var parsed = GitDiffParser.Parse(diff.Diff);
        Assert.Contains(parsed.Lines, l => l.Kind == "meta" && l.Text.TrimEnd('\t') == $"+++ b/{name}");
        Assert.Contains(parsed.Lines, l => l.Kind == "del" && l.Text == "héllo");
        Assert.Contains(parsed.Lines, l => l.Kind == "add" && l.Text == "héllo wörld ✓");

        Assert.True(await _git.IsUntrackedAsync(_project.Root, "nieuw/café.txt"));
    }

    [Fact]
    public async Task The_working_diff_is_for_one_literal_path()
    {
        _project.WriteFile("a.txt", "a\n");
        _project.WriteFile("b.txt", "b\n");
        _project.WriteFile("line-endings.txt", "one\ntwo\n");
        _project.InitGit();
        _project.WriteFile("a.txt", "A\n");
        _project.WriteFile("b.txt", "B\n");
        _project.WriteFile("line-endings.txt", "one\r\ntwo\n");

        var one = GitDiffParser.Parse((await _git.GetWorkingDiffAsync(_project.Root, "a.txt")).Diff);
        Assert.Single(one.Lines, l => l.Kind == "add");
        Assert.DoesNotContain(one.Lines, l => l.Text.Contains("b.txt"));

        // A pattern is no pattern here: "*.txt" names no file, so there is nothing to show.
        var glob = await _git.GetWorkingDiffAsync(_project.Root, "*.txt");
        Assert.Empty(GitDiffParser.Parse(glob.Diff).Lines);

        var cr = GitDiffParser.Parse((await _git.GetWorkingDiffAsync(_project.Root, "line-endings.txt")).Diff);
        Assert.Contains(cr.Lines, l => l.Kind == "add" && l.Text == "one" && l.Cr);
    }

    [Fact]
    public async Task Only_an_untracked_not_ignored_path_passes_the_gate()
    {
        _project.WriteFile(".gitignore", ".env\nlogs/\n");
        _project.WriteFile("tracked.txt", "t\n");
        _project.InitGit();
        _project.WriteFile(".env", "SECRET=1\n");
        _project.WriteFile("logs/run.log", "log\n");
        _project.WriteFile("new.txt", "n\n");
        _project.WriteFile("sub/new.txt", "n\n");

        Assert.True(await _git.IsUntrackedAsync(_project.Root, "new.txt"));
        Assert.True(await _git.IsUntrackedAsync(_project.Root, "sub/new.txt"));
        Assert.False(await _git.IsUntrackedAsync(_project.Root, ".env"));
        Assert.False(await _git.IsUntrackedAsync(_project.Root, "logs/run.log"));
        Assert.False(await _git.IsUntrackedAsync(_project.Root, "tracked.txt"));
        Assert.False(await _git.IsUntrackedAsync(_project.Root, "sub"));     // a folder is not the path git lists
        Assert.False(await _git.IsUntrackedAsync(_project.Root, "*.txt"));   // never a pattern
        Assert.False(await _git.IsUntrackedAsync(_project.Root, "missing.txt"));
    }

    [Fact]
    public async Task Commit_view_of_a_normal_commit()
    {
        _project.WriteFile("a.txt", "one\n");
        _project.WriteFile("old.txt", "old\n");
        _project.InitGit();
        var parent = Head();
        _project.WriteFile("a.txt", "one\ntwo\n");
        _project.WriteFile("new.txt", "n\n");
        File.Delete(Path.Combine(_project.Root, "old.txt"));
        TempProject.Git(_project.Root, "add", "-A");
        TempProject.Git(_project.Root, "commit", "-q", "-m", "Subject line", "-m", "Body one.\n\nBody two: ünï.");
        var sha = Head();

        Assert.Equal(sha, await _git.ResolveCommitAsync(_project.Root, sha[..7]));
        Assert.Null(await _git.ResolveCommitAsync(_project.Root, new string('0', 40)));

        var commit = await _git.GetCommitAsync(_project.Root, sha);

        Assert.NotNull(commit);
        Assert.Equal(sha, commit.Hash);
        Assert.Equal([parent], commit.Parents);
        Assert.Equal("test", commit.Author);
        Assert.True(DateTimeOffset.TryParse(commit.Date, out _), commit.Date);
        Assert.Equal("Subject line", commit.Subject);
        Assert.Equal("Body one.\n\nBody two: ünï.", commit.Body);
        Assert.Equal(
        [
            new GitChangedFile("a.txt", "modified", 1, 0, false),
            new GitChangedFile("new.txt", "added", 1, 0, false),
            new GitChangedFile("old.txt", "deleted", 0, 1, false),
        ], commit.Files);

        var diff = await _git.GetCommitDiffAsync(_project.Root, sha, "a.txt");
        Assert.True(diff.Result.Succeeded, diff.Result.Output);
        var lines = GitDiffParser.Parse(diff.Diff).Lines;
        Assert.Equal("diff --git a/a.txt b/a.txt", lines[0].Text);
        Assert.Single(lines, l => l.Kind == "add" && l.Text == "two" && l.New == 2);
    }

    [Fact]
    public async Task The_root_commit_shows_every_file_as_added()
    {
        _project.WriteFile("a.txt", "one\n");
        _project.WriteFile("dir/b.txt", "b1\nb2\n");
        _project.InitGit();
        var root = Head();

        var commit = await _git.GetCommitAsync(_project.Root, root);

        Assert.NotNull(commit);
        Assert.Empty(commit.Parents);
        Assert.Equal("seed", commit.Subject);
        Assert.Equal("", commit.Body);
        Assert.Equal(
        [
            new GitChangedFile("a.txt", "added", 1, 0, false),
            new GitChangedFile("dir/b.txt", "added", 2, 0, false),
        ], commit.Files);

        var lines = GitDiffParser.Parse((await _git.GetCommitDiffAsync(_project.Root, root, "dir/b.txt")).Diff).Lines;
        Assert.Equal(2, lines.Count(l => l.Kind == "add"));
    }

    [Fact]
    public async Task A_merge_commit_is_compared_with_its_first_parent()
    {
        _project.WriteFile("base.txt", "base\n");
        _project.InitGit();
        TempProject.Git(_project.Root, "switch", "-q", "-c", "side");
        _project.WriteFile("side.txt", "from side\n");
        Commit("side work");
        var side = Head();
        TempProject.Git(_project.Root, "switch", "-q", "main");
        _project.WriteFile("main.txt", "from main\n");
        Commit("main work");
        var first = Head();
        TempProject.Git(_project.Root, "merge", "-q", "--no-ff", "-m", "merge side", "side");
        var merge = Head();

        var commit = await _git.GetCommitAsync(_project.Root, merge);

        Assert.NotNull(commit);
        Assert.Equal([first, side], commit.Parents);
        // What the merge brought into the branch: side.txt, and not main.txt.
        Assert.Equal([new GitChangedFile("side.txt", "added", 1, 0, false)], commit.Files);

        var diff = await _git.GetCommitDiffAsync(_project.Root, merge, "side.txt");
        Assert.True(diff.Result.Succeeded, diff.Result.Output);
        Assert.Single(GitDiffParser.Parse(diff.Diff).Lines, l => l.Kind == "add" && l.Text == "from side");
        Assert.Empty(GitDiffParser.Parse((await _git.GetCommitDiffAsync(_project.Root, merge, "main.txt")).Diff).Lines);
    }
}

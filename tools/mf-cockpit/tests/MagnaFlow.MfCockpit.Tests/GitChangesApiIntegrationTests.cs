using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MagnaFlow.MfCockpit.Infrastructure;
using MagnaFlow.MfCockpit.Models;
using Microsoft.Extensions.DependencyInjection;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The changes page's endpoints (docs/specs/cockpit/changes.md) and the question Commit
/// all asks while a command runs (docs/specs/cockpit/project.md#git). The reads run against a real
/// git in a temp repo, because the boundary under test is what git itself lists; the commit-all
/// cases use FakeGitClient.</summary>
public class GitChangesApiIntegrationTests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly string _configPath;

    public GitChangesApiIntegrationTests()
    {
        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
        CockpitFactory.WriteConfig(_configPath, ("proj", _project.Root));
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private static string Q(string path) => Uri.EscapeDataString(path);

    [Fact]
    public async Task Changes_lists_the_tree_with_totals_and_a_default_message()
    {
        _project.WriteFile("src/a.cs", "one\n");
        _project.InitGit();
        _project.WriteFile("src/a.cs", "one\ntwo\n");
        _project.WriteFile("docs/specs/cockpit/page.md", "# Technical\n");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var changes = await client.GetFromJsonAsync<GitChangesResponse>("/api/projects/proj/git/changes");

        Assert.True(changes!.Available);
        Assert.Equal("main", changes.Branch);
        Assert.Equal(2, changes.Total);
        Assert.Equal(1, changes.Added);
        Assert.Equal(0, changes.Deleted);
        Assert.Equal(["docs/specs/cockpit/page.md", "src/a.cs"], changes.Files.Select(f => f.Path));
        Assert.Equal(["untracked", "modified"], changes.Files.Select(f => f.Status));
        Assert.Equal("page.md", changes.DefaultCommitMessage);
    }

    [Fact]
    public async Task Changes_caps_the_rows_at_500_and_keeps_the_real_total()
    {
        var files = Enumerable.Range(0, 620).Select(i => new GitChangedFile($"f{i:D4}.txt", "modified", 1, 2, false)).ToList();
        var git = new FakeGitClient { ChangesToReturn = new GitChanges(true, "main", files) };
        _project.InitGit();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var changes = await client.GetFromJsonAsync<GitChangesResponse>("/api/projects/proj/git/changes");

        Assert.Equal(500, changes!.Files.Count);
        Assert.Equal(620, changes.Total);
        Assert.Equal(620, changes.Added);
        Assert.Equal(1240, changes.Deleted);
    }

    [Fact]
    public async Task Diff_of_a_tracked_file_is_parsed_and_an_untracked_file_is_its_content()
    {
        _project.WriteFile("a.txt", "one\n");
        _project.InitGit();
        _project.WriteFile("a.txt", "ONE\n");
        _project.WriteFile("new dir/new.txt", "first\nsecond\n");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var tracked = await client.GetFromJsonAsync<GitDiffResponse>("/api/projects/proj/git/changes/diff?path=a.txt");
        Assert.Contains(tracked!.Lines, l => l.Kind == "del" && l.Text == "one" && l.Old == 1);
        Assert.Contains(tracked.Lines, l => l.Kind == "add" && l.Text == "ONE" && l.New == 1);
        Assert.Null(tracked.Error);

        var untracked = await client.GetFromJsonAsync<GitDiffResponse>($"/api/projects/proj/git/changes/diff?path={Q("new dir/new.txt")}");
        Assert.Equal([("add", 1, "first"), ("add", 2, "second")], untracked!.Lines.Select(l => (l.Kind, l.New ?? 0, l.Text)));
    }

    [Fact]
    public async Task An_ignored_file_is_never_served()
    {
        _project.WriteFile(".gitignore", ".env\n.magnaflow/\n");
        _project.InitGit();
        _project.WriteFile(".env", "SECRET=hunter2\n");
        _project.WriteFile(".magnaflow/0001-x/claude.log", "SECRET=hunter2\n");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        foreach (var path in new[] { ".env", ".magnaflow/0001-x/claude.log", "./.env", "sub/../.env" })
        {
            var response = await client.GetAsync($"/api/projects/proj/git/changes/diff?path={Q(path)}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("hunter2", body);
            if (response.StatusCode == HttpStatusCode.OK)
                Assert.Empty(JsonSerializer.Deserialize<GitDiffResponse>(body, JsonSerializerOptions.Web)!.Lines);
        }
    }

    [Fact]
    public async Task Untracked_binary_large_and_folder_paths_show_a_note_instead_of_content()
    {
        _project.InitGit();
        File.WriteAllBytes(_project.WriteFile("blob.bin", ""), [1, 2, 0, 3]);
        _project.WriteFile("big.txt", new string('x', 1024 * 1024 + 1));
        _project.WriteFile("empty.txt", "");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var binary = await client.GetFromJsonAsync<GitDiffResponse>("/api/projects/proj/git/changes/diff?path=blob.bin");
        Assert.Empty(binary!.Lines);
        Assert.Equal("binary file, 4 bytes", binary.Note);

        var big = await client.GetFromJsonAsync<GitDiffResponse>("/api/projects/proj/git/changes/diff?path=big.txt");
        Assert.Empty(big!.Lines);
        Assert.Equal("1048577 bytes, too large to show", big.Note);

        var empty = await client.GetFromJsonAsync<GitDiffResponse>("/api/projects/proj/git/changes/diff?path=empty.txt");
        Assert.Equal("empty file", empty!.Note);
    }

    [Fact]
    public async Task A_path_git_lists_but_that_is_no_regular_file_gets_a_note()
    {
        // A nested repository shows in git status as "dir/"; the fake plays git listing it.
        _project.InitGit();
        Directory.CreateDirectory(Path.Combine(_project.Root, "nested"));
        var git = new FakeGitClient();
        git.UntrackedPaths.Add("nested/");

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var diff = await client.GetFromJsonAsync<GitDiffResponse>($"/api/projects/proj/git/changes/diff?path={Q("nested/")}");

        Assert.Empty(diff!.Lines);
        Assert.Contains("not a regular file", diff.Note);
    }

    [Fact]
    public async Task An_untracked_symbolic_link_is_not_followed()
    {
        if (OperatingSystem.IsWindows())
            return; // creating a symlink needs a privilege there
        _project.InitGit();
        var outside = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".secret");
        File.WriteAllText(outside, "SECRET=hunter2\n");
        try
        {
            File.CreateSymbolicLink(Path.Combine(_project.Root, "link.txt"), outside);

            using var factory = new CockpitFactory(_configPath);
            using var client = factory.CreateClient();

            var response = await client.GetAsync("/api/projects/proj/git/changes/diff?path=link.txt");
            var body = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain("hunter2", body);
            Assert.Contains("symbolic link", body);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData(".")]
    [InlineData("")]
    public async Task A_path_outside_the_project_is_400_and_reaches_no_git_call(string path)
    {
        _project.InitGit();
        var git = new FakeGitClient();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/projects/proj/git/changes/diff?path={Q(path)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(git.DiffCalls);
    }

    [Fact]
    public async Task A_missing_path_parameter_is_400()
    {
        _project.InitGit();
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/projects/proj/git/changes/diff")).StatusCode);
    }

    [Fact]
    public async Task Gits_own_error_for_one_file_comes_back_in_the_response()
    {
        _project.InitGit();
        var git = new FakeGitClient { DiffToReturn = new GitFileDiff("", new GitCommandResult(128, "fatal: bad object HEAD", false)) };

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var diff = await client.GetFromJsonAsync<GitDiffResponse>("/api/projects/proj/git/changes/diff?path=a.txt");

        Assert.Empty(diff!.Lines);
        Assert.Contains("exit 128", diff.Error);
        Assert.Contains("fatal: bad object HEAD", diff.Error);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("--help")]
    [InlineData("main")]
    [InlineData("abc12")]                                      // hex, but shorter than 7
    [InlineData("0123456789abcdef0123456789abcdef01234567")]   // 40 hex that match no commit
    public async Task A_sha_that_is_no_commit_is_404(string sha)
    {
        _project.InitGit();

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        foreach (var url in new[] { $"/api/projects/proj/git/commits/{Q(sha)}", $"/api/projects/proj/git/commits/{Q(sha)}/diff?path=.gitkeep" })
        {
            var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains("no such commit", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_sha_that_is_not_hex_never_reaches_git()
    {
        _project.InitGit();
        var git = new FakeGitClient();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        foreach (var sha in new[] { "HEAD", "--help", "main", "abcdefg", "abc12" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/proj/git/commits/{Q(sha)}")).StatusCode);

        Assert.Empty(git.ResolveCalls);
    }

    [Fact]
    public async Task Commit_view_and_its_diff()
    {
        _project.WriteFile("a.txt", "one\n");
        _project.InitGit();
        _project.WriteFile("a.txt", "one\ntwo\n");
        TempProject.Git(_project.Root, "add", "-A");
        TempProject.Git(_project.Root, "commit", "-q", "-m", "second", "-m", "the body");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var info = await client.GetFromJsonAsync<ProjectGitInfoDto>("/api/projects/proj/git");
        var sha = info!.Commits[0].Hash;

        var commit = await client.GetFromJsonAsync<GitCommitResponse>($"/api/projects/proj/git/commits/{sha[..7]}");
        Assert.Equal(sha, commit!.Hash);
        Assert.Equal([info.Commits[1].Hash], commit.Parents);
        Assert.Equal("second", commit.Subject);
        Assert.Equal("the body", commit.Body);
        Assert.Equal(1, commit.Total);
        Assert.Equal(1, commit.Added);
        Assert.Equal([new GitChangedFile("a.txt", "modified", 1, 0, false)], commit.Files);

        var diff = await client.GetFromJsonAsync<GitDiffResponse>($"/api/projects/proj/git/commits/{sha}/diff?path=a.txt");
        Assert.Contains(diff!.Lines, l => l.Kind == "add" && l.Text == "two");

        foreach (var bad in new[] { "", "/etc/passwd", "../x" })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.GetAsync($"/api/projects/proj/git/commits/{sha}/diff?path={Q(bad)}")).StatusCode);
    }

    [Fact]
    public async Task The_commit_diff_route_never_reads_the_working_tree()
    {
        _project.InitGit();
        _project.WriteFile("new.txt", "UNTRACKED CONTENT\n");

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();
        var sha = (await client.GetFromJsonAsync<ProjectGitInfoDto>("/api/projects/proj/git"))!.Commits[0].Hash;

        var response = await client.GetAsync($"/api/projects/proj/git/commits/{sha}/diff?path=new.txt");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("UNTRACKED CONTENT", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/projects/nope/git/changes")]
    [InlineData("/api/projects/nope/git/changes/diff?path=a.txt")]
    [InlineData("/api/projects/nope/git/commits/0123456789abcdef")]
    [InlineData("/api/projects/nope/git/commits/0123456789abcdef/diff?path=a.txt")]
    public async Task An_unknown_project_is_404(string url)
    {
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);
    }

    [Theory]
    [InlineData("/api/projects/proj/git/changes")]
    [InlineData("/api/projects/proj/git/changes/diff?path=a.txt")]
    [InlineData("/api/projects/proj/git/commits/0123456789abcdef")]
    [InlineData("/api/projects/proj/git/commits/0123456789abcdef/diff?path=a.txt")]
    public async Task A_project_path_missing_on_disk_is_400(string url)
    {
        _project.Dispose();
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(url)).StatusCode);
    }

    // ---- Commit all asks while a command runs ----

    [Fact]
    public async Task Commit_all_without_the_flag_is_409_while_a_command_runs()
    {
        _project.WriteCmd("0001-busy", status: "running");
        _project.InitGit();
        var git = new FakeGitClient();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/projects/proj/git/commit-all", new { message = "wip" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("running").GetBoolean());
        Assert.Contains("a command is currently running", body.GetProperty("error").GetString());
        Assert.Empty(git.CommitAllCalls);
        Assert.Empty(git.PushCalls);
    }

    [Fact]
    public async Task Commit_all_with_confirmRunning_commits_while_a_command_runs()
    {
        _project.WriteCmd("0001-busy", status: "running");
        _project.InitGit();
        var git = new FakeGitClient();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/projects/proj/git/commit-all", new { message = "wip", confirmRunning = true });

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CommitAllResponse>();
        Assert.True(result!.Committed);
        Assert.Equal("wip", Assert.Single(git.CommitAllCalls).Message);
    }

    [Fact]
    public async Task Commit_all_without_a_running_command_needs_no_flag()
    {
        _project.WriteCmd("0001-done", status: "done");
        _project.InitGit();
        var git = new FakeGitClient();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/projects/proj/git/commit-all", new { message = "wip" });

        response.EnsureSuccessStatusCode();
        Assert.Single(git.CommitAllCalls);
    }

    [Fact]
    public async Task An_empty_message_is_still_400_before_the_question()
    {
        _project.WriteCmd("0001-busy", status: "running");
        _project.InitGit();

        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(new FakeGitClient()));
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/projects/proj/git/commit-all", new { message = " " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

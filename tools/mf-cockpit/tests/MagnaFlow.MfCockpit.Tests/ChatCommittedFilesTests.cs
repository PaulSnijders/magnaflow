using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MagnaFlow.MfCockpit.Agents;
using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Config;
using Microsoft.Extensions.DependencyInjection;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>
/// `files: committed` in the chat, the relative `Reading` step and the delete call
/// (docs/specs/cockpit/chat.md, docs/specs/concepts/agent-profiles.md "The committed view").
/// The agent is a scripted IChatRunner or a fake process, so every case runs on every OS; the
/// view itself is tested against real git in the worker's CommittedViewTests (the same file).
/// </summary>
public class ChatCommittedFilesTests : IDisposable
{
    private const string Session = "11111111-2222-3333-4444-555555555555";

    private readonly TempProject _project = new();
    private readonly string _configPath;
    private readonly string _transcripts;
    private readonly ScriptedRunner _runner = new();

    public ChatCommittedFilesTests()
    {
        var scratch = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N"));
        _configPath = scratch + ".yml";
        _transcripts = scratch + "-claude-projects";
        Directory.CreateDirectory(_transcripts);
        CockpitFactory.WriteConfig(_configPath, ("proj", _project.Root));
        _project.WriteFile(".magnaflow/config.yml", """
            agent:
              profiles:
                chat:
                  access: read
                app-chat:
                  access: read
                  files: committed
            """);
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
        try { Directory.Delete(_transcripts, recursive: true); } catch { /* best effort */ }
    }

    private CockpitFactory Factory() => new(_configPath, s =>
    {
        s.AddSingleton<IChatRunner>(_runner);
        s.AddSingleton(new ChatTranscripts(_transcripts));
    });

    private string View => CommittedView.PathFor(_project.Root);

    private sealed class ScriptedRunner : IChatRunner
    {
        public List<(string Message, string? Resume, string? Profile)> Calls { get; } = [];
        public List<string> Lines { get; set; } = [];
        public Queue<ChatRunResult> Results { get; } = new();

        /// <summary>When set, a run signals <see cref="Entered"/> and waits for it.</summary>
        public TaskCompletionSource? Gate { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ChatRunResult> RunAsync(string projectRoot, string message, string? resumeSessionId,
            Action<string> onRawOutputLine, CancellationToken cancellationToken = default) =>
            RunAsync(projectRoot, message, resumeSessionId, null, onRawOutputLine, cancellationToken);

        public async Task<ChatRunResult> RunAsync(string projectRoot, string message, string? resumeSessionId, string? profile,
            Action<string> onRawOutputLine, CancellationToken cancellationToken = default)
        {
            Calls.Add((message, resumeSessionId, profile));
            foreach (var line in Lines)
                onRawOutputLine(line);
            if (Gate is not null)
            {
                Entered.TrySetResult();
                await Gate.Task;
            }
            return Results.Count > 0 ? Results.Dequeue() : new ChatRunResult(0, Session, "reply", false);
        }
    }

    private static async Task<(HttpStatusCode Status, List<(string Type, JsonElement Frame)> Frames, string? ChatId)> PostAsync(
        HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        var frames = new List<(string, JsonElement)>();
        string? chatId = null;
        if (response.IsSuccessStatusCode)
        {
            foreach (var line in text.Split('\n').Where(l => l.StartsWith("data: ")))
            {
                var root = JsonDocument.Parse(line["data: ".Length..]).RootElement.Clone();
                var type = root.GetProperty("type").GetString()!;
                if (type == "start")
                    chatId = root.GetProperty("chatId").GetString();
                frames.Add((type, root));
            }
        }
        return (response.StatusCode, frames, chatId);
    }

    private static List<string> Texts(List<(string Type, JsonElement Frame)> frames, string type) =>
        frames.Where(f => f.Type == type).Select(f => f.Frame.GetProperty("text").GetString()!).ToList();

    private static string Read(string path) =>
        "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Read\",\"input\":{\"file_path\":"
        + JsonSerializer.Serialize(path) + "}}]}}";

    private JsonElement StoredChat(string chatId) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(ChatStore.Dir(_project.Root), chatId + ".json"))).RootElement.Clone();

    // ---- the key ----

    [Fact]
    public void Files_committed_parses_on_a_read_profile_only()
    {
        var read = ProjectConfigReader.ReadAgentProfiles(_project.Root);
        Assert.Empty(read.Invalid);
        Assert.False(read.Profiles.Single(p => p.Name == "chat").CommittedFiles);
        Assert.True(read.Profiles.Single(p => p.Name == "app-chat").CommittedFiles);

        _project.WriteFile(".magnaflow/config.yml",
            "agent:\n  profiles:\n    a:\n      access: read\n      files: tracked\n    b:\n      access: write\n      files: committed\n");
        read = ProjectConfigReader.ReadAgentProfiles(_project.Root);
        Assert.Empty(read.Profiles);
        Assert.Contains(read.Invalid, p => p.StartsWith("agent.profiles.a.files must be committed"));
        Assert.Contains(read.Invalid, p => p.StartsWith("agent.profiles.b.files is only for access: read"));
    }

    // ---- where the agent starts ----

    [Fact]
    public async Task The_agent_starts_in_the_view_with_the_same_flags_when_the_profile_says_so()
    {
        var processes = new FakeProcessRunner();
        var prepared = new List<string>();
        var runner = new ClaudeChatRunner(processes, new ChatConfig(),
            root => { prepared.Add(root); return Task.FromResult<(string?, string?)>((View, null)); });

        await runner.RunAsync(_project.Root, "hi", null, "app-chat", _ => { });
        await runner.RunAsync(_project.Root, "hi", null, null, _ => { });

        Assert.Equal([_project.Root], prepared);
        Assert.Equal([View, _project.Root], processes.WorkingDirectories);
        // `files` changes the directory only.
        Assert.Equal(processes.Calls[1].Arguments, processes.Calls[0].Arguments);
    }

    [Fact]
    public async Task A_view_that_cannot_be_prepared_starts_no_agent()
    {
        var processes = new FakeProcessRunner();
        var runner = new ClaudeChatRunner(processes, new ChatConfig(),
            _ => Task.FromResult<(string?, string?)>((null, "git rev-parse HEAD failed: not a git repository")));

        var result = await runner.RunAsync(_project.Root, "hi", "abc", "app-chat", _ => { });

        Assert.Empty(processes.Calls);
        Assert.Null(result.FinalText);
        Assert.Equal(
            "The chat did not run: the committed files could not be prepared: git rev-parse HEAD failed: not a git repository",
            result.ConfigError);
    }

    [Fact]
    public async Task Without_the_seam_a_project_that_is_no_git_repository_starts_no_agent()
    {
        // The real prepare, with a process seam that answers like git outside a repository.
        var processes = new FakeProcessRunner { OnRun = (_, _, _, _) => new Infrastructure.ProcessResult(128, "", "fatal: not a git repository", false) };
        var runner = new ClaudeChatRunner(processes, new ChatConfig());

        var result = await runner.RunAsync(_project.Root, "hi", null, "app-chat", _ => { });

        Assert.All(processes.Calls, c => Assert.Equal("git", c.Executable));
        Assert.Contains("the committed files could not be prepared: git rev-parse HEAD failed: fatal: not a git repository", result.ConfigError);
    }

    [Fact]
    public async Task The_prepare_failure_is_one_stored_notice_and_done_without_a_final_text()
    {
        const string error = "The chat did not run: the committed files could not be prepared: no git";
        _runner.Results.Enqueue(new ChatRunResult(2, null, null, false, error));
        using var factory = Factory();
        using var client = factory.CreateClient();

        var sent = await PostAsync(client, "/api/projects/proj/chat", new { message = "hi", profile = "app-chat" });

        Assert.Equal([error], Texts(sent.Frames, "notice"));
        Assert.Equal(JsonValueKind.Null, sent.Frames.Last().Frame.GetProperty("finalText").ValueKind);
        var stored = StoredChat(sent.ChatId!);
        Assert.Contains(stored.GetProperty("messages").EnumerateArray(),
            m => m.GetProperty("role").GetString() == "notice" && m.GetProperty("text").GetString() == error);
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("sessionId").ValueKind);
    }

    // ---- the session and the view ----

    [Fact]
    public async Task A_session_of_the_view_is_marked_and_resumed()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        var first = await PostAsync(client, "/api/projects/proj/chat", new { message = "one", profile = "app-chat" });
        var second = await PostAsync(client, "/api/projects/proj/chat", new { message = "two", chatId = first.ChatId });

        Assert.Equal("committed", StoredChat(first.ChatId!).GetProperty("sessionFiles").GetString());
        Assert.Empty(Texts(second.Frames, "notice"));
        Assert.Equal([("one", null, "app-chat"), ("two", Session, "app-chat")], _runner.Calls);
    }

    [Fact]
    public async Task A_session_from_the_project_root_is_never_resumed_in_the_view()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        // The default profile reads the project directory when the chat starts ...
        var first = await PostAsync(client, "/api/projects/proj/chat", new { message = "one" });
        Assert.Equal(JsonValueKind.Null, StoredChat(first.ChatId!).GetProperty("sessionFiles").ValueKind);
        // ... and is then held to the committed files.
        _project.WriteFile(".magnaflow/config.yml", "agent:\n  profiles:\n    chat:\n      access: read\n      files: committed\n");

        var second = await PostAsync(client, "/api/projects/proj/chat", new
        {
            message = "two", chatId = first.ChatId,
            history = new[] { new { role = "user", text = "one" }, new { role = "agent", text = "reply" } },
        });

        Assert.Equal([ChatTurn.ResumeFailedCarriedOverNotice], Texts(second.Frames, "notice"));
        Assert.Equal(2, _runner.Calls.Count);
        Assert.Null(_runner.Calls[1].Resume);
        Assert.StartsWith(ChatTurn.HistoryHeading, _runner.Calls[1].Message);
        Assert.Equal("reply", second.Frames.Last().Frame.GetProperty("finalText").GetString());
        Assert.Equal("committed", StoredChat(first.ChatId!).GetProperty("sessionFiles").GetString());

        // From here on it resumes as any chat does.
        var third = await PostAsync(client, "/api/projects/proj/chat", new { message = "three", chatId = first.ChatId });
        Assert.Empty(Texts(third.Frames, "notice"));
        Assert.Equal(Session, _runner.Calls[2].Resume);
    }

    [Fact]
    public async Task Make_this_a_command_does_not_resume_a_project_root_session_in_the_view()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var first = await PostAsync(client, "/api/projects/proj/chat", new { message = "one" });
        _project.WriteFile(".magnaflow/config.yml", "agent:\n  profiles:\n    chat:\n      access: read\n      files: committed\n");

        var command = await PostAsync(client, "/api/projects/proj/chat/command", new { chatId = first.ChatId });

        Assert.Single(_runner.Calls); // no agent for the command
        Assert.Equal(ChatTurn.ResumeFailedCommandError, command.Frames.Last().Frame.GetProperty("commandError").GetString());
        Assert.Equal(Session, StoredChat(first.ChatId!).GetProperty("sessionId").GetString());
    }

    // ---- step lines ----

    [Theory]
    [InlineData("/srv/proj/docs/specs/doel.md", "/srv/proj", "docs/specs/doel.md")]
    [InlineData("/srv/proj/docs/specs/doel.md", "/srv/proj/", "docs/specs/doel.md")]
    [InlineData("/srv/proj/.magnaflow/committed/docs/a.md", "/srv/proj/.magnaflow/committed", "docs/a.md")]
    [InlineData("/srv/proj/.env", "/srv/proj/.magnaflow/committed", "/srv/proj/.env")]
    [InlineData("/srv/project-two/a.md", "/srv/proj", "/srv/project-two/a.md")]
    [InlineData("/etc/passwd", "/srv/proj", "/etc/passwd")]
    [InlineData("/srv/proj", "/srv/proj", "/srv/proj")]
    [InlineData("/srv/proj/../other/x", "/srv/proj", "/srv/proj/../other/x")]
    [InlineData("docs/a.md", "/srv/proj", "docs/a.md")]
    [InlineData(@"C:\work\proj\docs\a.md", @"C:\work\proj", "docs/a.md")]
    public void Reading_is_relative_inside_the_working_directory_and_unchanged_outside(string path, string directory, string expected)
    {
        Assert.Equal("Reading " + expected, new ChatFrames(directory).Read(Read(path)).Step);
        // Without a working directory nothing changes.
        Assert.Equal("Reading " + path, new ChatFrames().Read(Read(path)).Step);
    }

    [Fact]
    public async Task The_chat_words_Reading_against_the_directory_its_agent_runs_in()
    {
        var root = Path.GetFullPath(_project.Root);
        _runner.Lines = [Read(Path.Combine(root, "docs", "a.md")), Read(Path.Combine(View, "docs", "b.md")), Read("/etc/hostname")];
        using var factory = Factory();
        using var client = factory.CreateClient();

        var inRoot = await PostAsync(client, "/api/projects/proj/chat", new { message = "hi" });
        var inView = await PostAsync(client, "/api/projects/proj/chat", new { message = "hi", profile = "app-chat" });

        Assert.Equal(["Reading docs/a.md", "Reading .magnaflow/committed/docs/b.md", "Reading /etc/hostname"], Texts(inRoot.Frames, "step"));
        // Outside the view the path stays absolute, and so is cut at the step length: the temp
        // directory alone can pass it (a Windows profile path).
        var outside = Path.Combine(root, "docs", "a.md");
        if (outside.Length > ChatFrames.StepArgumentMax)
            outside = outside[..(ChatFrames.StepArgumentMax - 1)] + "…";
        Assert.Equal(["Reading " + outside, "Reading docs/b.md", "Reading /etc/hostname"], Texts(inView.Frames, "step"));
        // The raw lines stay the agent's own.
        Assert.Equal(_runner.Lines, Texts(inView.Frames, "line"));
    }

    // ---- delete ----

    [Fact]
    public async Task Delete_removes_the_chat_and_the_agents_transcript()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var sent = await PostAsync(client, "/api/projects/proj/chat", new { message = "hi" });
        var folder = Path.Combine(_transcripts, "-srv-proj--magnaflow-committed");
        Directory.CreateDirectory(Path.Combine(folder, Session));
        File.WriteAllText(Path.Combine(folder, Session + ".jsonl"), "{}");
        File.WriteAllText(Path.Combine(folder, "99999999-2222-3333-4444-555555555555.jsonl"), "{}");

        using var response = await client.DeleteAsync($"/api/projects/proj/chats/{sent.ChatId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessionRemoved").GetBoolean());
        Assert.False(File.Exists(Path.Combine(ChatStore.Dir(_project.Root), sent.ChatId + ".json")));
        Assert.False(File.Exists(Path.Combine(folder, Session + ".jsonl")));
        Assert.False(Directory.Exists(Path.Combine(folder, Session)));
        Assert.True(File.Exists(Path.Combine(folder, "99999999-2222-3333-4444-555555555555.jsonl")));
        Assert.Equal("[]", await client.GetStringAsync("/api/projects/proj/chats"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/proj/chats/{sent.ChatId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/projects/proj/chats/{sent.ChatId}")).StatusCode);
    }

    [Fact]
    public async Task Delete_without_a_transcript_still_removes_the_chat()
    {
        _runner.Results.Enqueue(new ChatRunResult(0, "not-a-session-id/../x", "reply", false));
        using var factory = Factory();
        using var client = factory.CreateClient();
        var sent = await PostAsync(client, "/api/projects/proj/chat", new { message = "hi" });

        using var response = await client.DeleteAsync($"/api/projects/proj/chats/{sent.ChatId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sessionRemoved").GetBoolean());
        Assert.Equal("[]", await client.GetStringAsync("/api/projects/proj/chats"));
    }

    [Theory]
    [InlineData("abc123")]
    [InlineData("NOT-AN-ID")]
    public async Task Delete_of_an_unknown_or_malformed_chat_is_a_404(string chatId)
    {
        using var factory = Factory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/projects/proj/chats/{chatId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/projects/nope/chats/abc123")).StatusCode);
    }

    [Fact]
    public async Task Delete_while_a_reply_runs_is_a_409_and_keeps_the_chat()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var first = await PostAsync(client, "/api/projects/proj/chat", new { message = "one" });
        _runner.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reply = PostAsync(client, "/api/projects/proj/chat", new { message = "two", chatId = first.ChatId });
        await _runner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var during = await client.DeleteAsync($"/api/projects/proj/chats/{first.ChatId}");
        _runner.Gate.SetResult();
        await reply;

        Assert.Equal(HttpStatusCode.Conflict, during.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/proj/chats/{first.ChatId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/projects/proj/chats/{first.ChatId}")).StatusCode);
    }
}

using System.Diagnostics;
using System.Net;
using MagnaFlow.MfCockpit.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>
/// Chat end-to-end against a stub agent executable, the same swap-the-command mechanism the
/// worker's and mf-watch's own validation used (ontwerp-v0.1.md's own requirement): chat.command
/// points at fixtures/chat-stub.cmd, which echoes a fixed stream-json reply with a session_id.
/// </summary>
public class ChatE2ETests : IDisposable
{
    private readonly TempProject _project = new();
    private readonly string _configPath;

    public ChatE2ETests()
    {
        _project.WriteCmd("0001-hello", status: "ready");
        _configPath = Path.Combine(Path.GetTempPath(), "mf-cockpit-tests", Guid.NewGuid().ToString("N") + ".yml");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
    }

    public void Dispose()
    {
        _project.Dispose();
        try { File.Delete(_configPath); } catch { /* best effort */ }
    }

    private static string StubPath(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Fact]
    public async Task Chat_streams_lines_and_reuses_session_id_on_the_second_message()
    {
        if (!OperatingSystem.IsWindows()) return; // fixtures are .cmd stubs
        CockpitFactory.WriteConfig(_configPath, (StubPath("chat-stub.cmd"), TimeoutMinutes: 1.0), ("proj", _project.Root));

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "hello", chatId: null);
        Assert.True(first.LineFrames.Count >= 2, "expected more than one streamed line frame — streaming, not one shot");
        Assert.Equal("stub-session-001", first.SessionId);
        Assert.False(first.TimedOut);
        Assert.NotNull(first.ChatId);
        // The "done" frame's finalText is the distilled reply (the stream's terminal "result"
        // event), not a concatenation of every raw line — that's what the chat UI renders.
        Assert.Equal("first reply", first.FinalText);

        var second = await SendChatAsync(client, "again", first.ChatId);
        Assert.Equal("stub-session-001", second.SessionId);
        Assert.Equal("resumed reply", second.FinalText);
        // The stub echoes back whatever --resume value it received — confirming the cockpit
        // actually passed the first call's session id into the second call's argv.
        Assert.Contains(second.LineFrames, l => l.Contains("\"resumed_from\":\"stub-session-001\""));
    }

    [Fact]
    public async Task Chat_timeout_kills_a_hanging_stub()
    {
        if (!OperatingSystem.IsWindows()) return; // fixtures are .cmd stubs
        CockpitFactory.WriteConfig(_configPath, (StubPath("chat-stub-hang.cmd"), TimeoutMinutes: 0.05), ("proj", _project.Root));

        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var stopwatch = Stopwatch.StartNew();
        var result = await SendChatAsync(client, "hello", chatId: null, overallTimeout: TimeSpan.FromSeconds(30));
        stopwatch.Stop();

        Assert.True(result.TimedOut);
        // 0.05 min = 3s configured timeout; the stub sleeps ~1 hour — completing well under that
        // proves the process was actually killed, not merely outlasted.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), $"took {stopwatch.Elapsed} — timeout did not kill the process promptly");
    }

    // ---- history, resume fallback and Make this a command (0042, 0042C) ----
    // A POSIX shell stub written per test: these run on Linux (where the live worker builds and
    // tests) and skip on Windows, the mirror image of the .cmd fixtures above. Its behaviour is
    // read from a "mode" file next to it, so one test can switch it between requests.

    private string WriteShellStub()
    {
        var dir = Path.Combine(_project.Root, "stub");
        Directory.CreateDirectory(dir);
        var stub = Path.Combine(dir, "chat-stub.sh");
        File.WriteAllText(stub, """
            #!/bin/sh
            RESUMED=""
            while [ $# -gt 0 ]; do
              if [ "$1" = "--resume" ]; then RESUMED="$2"; fi
              shift
            done
            cat > /dev/null
            MODE=$(cat "$(dirname "$0")/mode" 2>/dev/null)
            printf '%s\n' '{"type":"system","subtype":"init"}'
            printf '%s\n' '{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Read","input":{"file_path":"README.md"}}]}}'
            if [ -n "$RESUMED" ] && [ "$MODE" = "failresume" ]; then
              echo "No conversation found with session ID: $RESUMED" >&2
              exit 1
            fi
            case "$MODE" in
              build) printf '%s\n' '{"type":"result","subtype":"success","session_id":"stub-session-001","result":"# Blue header\n\nMake the header blue. Done when it is blue."}' ;;
              buildnotitle) printf '%s\n' '{"type":"result","subtype":"success","session_id":"stub-session-001","result":"  \n  "}' ;;
              *)
                if [ -n "$RESUMED" ]; then
                  printf '%s\n' '{"type":"result","subtype":"success","session_id":"'"$RESUMED"'","result":"resumed reply","resumed_from":"'"$RESUMED"'"}'
                else
                  printf '%s\n' '{"type":"result","subtype":"success","session_id":"stub-session-002","result":"first reply"}'
                fi ;;
            esac
            exit 0
            """.Replace("\r\n", "\n"));
        File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        CockpitFactory.WriteConfig(_configPath, (stub, TimeoutMinutes: 1.0), ("proj", _project.Root));
        return dir;
    }

    private static void SetMode(string stubDir, string mode) => File.WriteAllText(Path.Combine(stubDir, "mode"), mode);

    [Fact]
    public async Task A_chat_survives_a_cockpit_restart_and_still_resumes()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        WriteShellStub();

        ChatResult first;
        using (var factory = new CockpitFactory(_configPath))
        using (var client = factory.CreateClient())
            first = await SendChatAsync(client, "Context: page\n\nhello", chatId: null, title: "hello");

        Assert.Equal("stub-session-002", first.SessionId);
        Assert.Matches("^[0-9a-f]{32}$", first.ChatId);
        Assert.True(first.DurationMs >= 0);

        using var factory2 = new CockpitFactory(_configPath);
        using var client2 = factory2.CreateClient();
        var second = await SendChatAsync(client2, "again", first.ChatId);

        Assert.Equal("resumed reply", second.FinalText);
        Assert.Contains(second.LineFrames, l => l.Contains("\"resumed_from\":\"stub-session-002\""));

        var chat = await client2.GetFromJsonAsync<JsonElement>($"/api/projects/proj/chats/{first.ChatId}");
        Assert.Equal("hello", chat.GetProperty("title").GetString());
        Assert.Equal("stub-session-002", chat.GetProperty("sessionId").GetString());
        var messages = chat.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "agent", "user", "agent"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("Context: page\n\nhello", messages[0].GetProperty("text").GetString());
        Assert.Equal("first reply", messages[1].GetProperty("markdown").GetString());
        Assert.True(messages[1].GetProperty("durationMs").GetInt64() >= 0);
        Assert.False(messages[1].GetProperty("timedOut").GetBoolean());
        Assert.Equal(0, chat.GetProperty("commands").GetArrayLength());

        var list = await client2.GetFromJsonAsync<JsonElement>("/api/projects/proj/chats");
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal(first.ChatId, item.GetProperty("id").GetString());
        Assert.Equal("hello", item.GetProperty("title").GetString());
        Assert.True(item.TryGetProperty("updated", out _));
    }

    [Fact]
    public async Task A_lost_session_gives_a_notice_and_one_fresh_run()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        var stubDir = WriteShellStub();
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "hello", chatId: null);
        SetMode(stubDir, "failresume");
        var second = await SendChatAsync(client, "again", first.ChatId);

        Assert.Single(second.Notices);
        Assert.Equal("first reply", second.FinalText); // the fresh run, without --resume
        Assert.Equal("stub-session-002", second.SessionId);

        var chat = await client.GetFromJsonAsync<JsonElement>($"/api/projects/proj/chats/{first.ChatId}");
        Assert.Equal(["user", "agent", "user", "notice", "agent"],
            chat.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
    }

    [Fact]
    public async Task Chat_ids_are_checked_on_every_endpoint()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        WriteShellStub();
        using var factory = new CockpitFactory(_configPath);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/projects/proj/chats/abc")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/projects/proj/chats/ABC")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/projects/nope/chats")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/projects/proj/chat", new { message = "hi", chatId = "../x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/projects/proj/chat/command", new { chatId = "Not-Valid" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/projects/proj/chat/command", new { chatId = "abc" })).StatusCode);
        Assert.Equal("[]", await client.GetStringAsync("/api/projects/proj/chats"));
    }

    [Fact]
    public async Task Make_this_a_command_creates_a_draft_without_waking_and_records_the_id()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        var stubDir = WriteShellStub();
        var git = new FakeGitClient();
        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "make the header blue", chatId: null);
        SetMode(stubDir, "build");
        var build = await SendChatAsync(client, null, first.ChatId, path: "/api/projects/proj/chat/command");

        Assert.Null(build.CommandError);
        Assert.Equal("0002-blue-header", build.CommandId);
        var cmd = File.ReadAllText(_project.CmdPath("0002-blue-header"));
        Assert.Contains("status: draft", cmd);
        Assert.Contains("Make the header blue. Done when it is blue.", cmd);
        Assert.Equal("cockpit: create draft 0002-blue-header", Assert.Single(git.Commits).Message);
        Assert.False(File.Exists(Path.Combine(_project.Root, ".magnaflow", "mf-watch.wake")));

        var chat = await client.GetFromJsonAsync<JsonElement>($"/api/projects/proj/chats/{first.ChatId}");
        Assert.Equal(["0002-blue-header"], chat.GetProperty("commands").EnumerateArray().Select(c => c.GetString()));
        var messages = chat.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal("Make this a command", messages[2].GetProperty("text").GetString());
        Assert.Equal("agent", messages[3].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Make_this_a_command_without_a_title_gives_a_command_error_and_writes_nothing()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        var stubDir = WriteShellStub();
        var git = new FakeGitClient();
        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "make the header blue", chatId: null);
        SetMode(stubDir, "buildnotitle");
        var build = await SendChatAsync(client, null, first.ChatId, path: "/api/projects/proj/chat/command");

        Assert.Null(build.CommandId);
        Assert.False(string.IsNullOrEmpty(build.CommandError));
        Assert.Empty(git.Commits);
        Assert.Single(Directory.GetFiles(_project.PromptsDir)); // only the fixture's 0001
        Assert.False(File.Exists(Path.Combine(_project.Root, ".magnaflow", "mf-watch.wake")));
    }

    [Fact]
    public async Task Make_this_a_command_on_a_lost_session_does_not_retry_fresh()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        var stubDir = WriteShellStub();
        var git = new FakeGitClient();
        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "make the header blue", chatId: null);
        SetMode(stubDir, "failresume");
        var build = await SendChatAsync(client, null, first.ChatId, path: "/api/projects/proj/chat/command");

        Assert.Equal("the agent session could not be resumed", build.CommandError);
        Assert.Empty(build.Notices);
        Assert.Empty(git.Commits);
    }

    [Fact]
    public async Task Make_this_a_command_reports_written_but_not_committed_when_the_commit_fails()
    {
        if (OperatingSystem.IsWindows()) return; // shell stub
        var stubDir = WriteShellStub();
        var git = new FakeGitClient { ThrowOnCommit = true };
        using var factory = new CockpitFactory(_configPath, s => s.AddSingleton<IGitClient>(git));
        using var client = factory.CreateClient();

        var first = await SendChatAsync(client, "make the header blue", chatId: null);
        SetMode(stubDir, "build");
        var result = await SendChatAsync(client, null, first.ChatId, path: "/api/projects/proj/chat/command");

        Assert.Null(result.CommandId);
        Assert.StartsWith("written but not committed", result.CommandError);
    }

    private sealed record ChatResult(
        string? ChatId, string? SessionId, string? FinalText, bool TimedOut, List<string> LineFrames,
        List<string>? NoticeFrames = null, long DurationMs = -1, string? CommandId = null, string? CommandError = null)
    {
        public List<string> Notices => NoticeFrames ?? [];
    }

    private static async Task<ChatResult> SendChatAsync(
        HttpClient client, string? message, string? chatId, TimeSpan? overallTimeout = null, string? title = null,
        string path = "/api/projects/proj/chat")
    {
        using var cts = new CancellationTokenSource(overallTimeout ?? TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = message is null ? JsonContent.Create(new { chatId }) : JsonContent.Create(new { message, chatId, title }),
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        string? chatIdOut = null;
        string? sessionId = null;
        string? finalText = null;
        var timedOut = false;
        var lineFrames = new List<string>();
        var notices = new List<string>();

        string? line;
        while ((line = await reader.ReadLineAsync(cts.Token)) is not null)
        {
            if (!line.StartsWith("data: "))
                continue;
            using var doc = JsonDocument.Parse(line["data: ".Length..]);
            var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "start":
                    chatIdOut = root.GetProperty("chatId").GetString();
                    break;
                case "notice":
                    notices.Add(root.GetProperty("text").GetString() ?? "");
                    break;
                case "line":
                    lineFrames.Add(root.GetProperty("text").GetString() ?? "");
                    break;
                case "done":
                    sessionId = root.TryGetProperty("sessionId", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : null;
                    finalText = root.TryGetProperty("finalText", out var ft) && ft.ValueKind == JsonValueKind.String ? ft.GetString() : null;
                    timedOut = root.GetProperty("timedOut").GetBoolean();
                    return new ChatResult(chatIdOut, sessionId, finalText, timedOut, lineFrames, notices,
                        root.GetProperty("durationMs").GetInt64(),
                        root.TryGetProperty("commandId", out var cid) && cid.ValueKind == JsonValueKind.String ? cid.GetString() : null,
                        root.TryGetProperty("commandError", out var be) && be.ValueKind == JsonValueKind.String ? be.GetString() : null);
            }
        }

        return new ChatResult(chatIdOut, sessionId, finalText, timedOut, lineFrames);
    }
}

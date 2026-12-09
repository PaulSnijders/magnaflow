using MagnaFlow.MfCockpit.Chat;

namespace MagnaFlow.MfCockpit.Tests;

public class ChatTurnTests
{
    [Theory]
    [InlineData("# Blue header\n\nMake the header blue.", "Blue header", "Make the header blue.")]
    [InlineData("Title: \"Blue header\"\nMake it blue.", "Blue header", "Make it blue.")]
    [InlineData("**Blue header**\n\n## What\nBlue.", "Blue header", "## What\nBlue.")]
    [InlineData("\n\n  \n## **Title: Blue header**\r\n\r\nBody\r\n", "Blue header", "Body")]
    [InlineData("Here is the command:\nBody", "Here is the command:", "Body")]
    public void ParseCommand_takes_the_first_non_empty_line_as_title(string text, string title, string body)
    {
        var parsed = ChatTurn.ParseCommand(text);
        Assert.Null(parsed.Error);
        Assert.Equal(title, parsed.Title);
        Assert.Equal(body, parsed.Body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData("# Only a title\n\n   ")]
    [InlineData("##\nbody")]
    public void ParseCommand_without_title_or_body_is_an_error(string? text)
    {
        var parsed = ChatTurn.ParseCommand(text);
        Assert.NotNull(parsed.Error);
    }

    [Fact]
    public async Task A_config_error_is_not_taken_for_a_lost_session()
    {
        var runner = new ScriptedRunner(new ChatRunResult(2, "s1", null, false, "invalid chat profile"));
        var chat = new ChatStore(new FakeClock(), new FakeCockpitLog()).New("abc", "t");
        chat.SessionId = "s1";
        var notices = new List<string>();

        var result = await ChatTurn.RunWithResumeFallbackAsync(runner, "/p", "hi", chat, notices.Add, _ => { }, CancellationToken.None);

        Assert.Equal("invalid chat profile", result.ConfigError);
        Assert.Single(runner.ResumeIds);
        Assert.Empty(notices);
        Assert.Equal("s1", chat.SessionId);
    }

    private sealed class ScriptedRunner(params ChatRunResult[] results) : IChatRunner
    {
        private int _next;
        public List<string?> ResumeIds { get; } = [];

        public Task<ChatRunResult> RunAsync(string projectRoot, string message, string? resumeSessionId,
            Action<string> onRawOutputLine, CancellationToken cancellationToken = default)
        {
            ResumeIds.Add(resumeSessionId);
            return Task.FromResult(results[_next++]);
        }
    }

    private static ChatRecord Chat(string? sessionId) => new() { Id = "c", SessionId = sessionId };

    [Fact]
    public async Task A_failed_resume_sends_a_notice_and_runs_once_more_fresh()
    {
        var runner = new ScriptedRunner(new ChatRunResult(1, "old", null, false), new ChatRunResult(0, "new", "fresh reply", false));
        var chat = Chat("old");
        var notices = new List<string>();

        var result = await ChatTurn.RunWithResumeFallbackAsync(runner, "/p", "hi", chat, notices.Add, _ => { }, CancellationToken.None);

        Assert.Equal("fresh reply", result.FinalText);
        Assert.Equal(["old", null], runner.ResumeIds);
        Assert.Equal([ChatTurn.ResumeFailedNotice], notices);
        Assert.Null(chat.SessionId);
        Assert.Equal("notice", Assert.Single(chat.Messages).Role);
    }

    [Fact]
    public async Task A_successful_resume_runs_once()
    {
        var runner = new ScriptedRunner(new ChatRunResult(0, "old", "reply", false));
        var result = await ChatTurn.RunWithResumeFallbackAsync(runner, "/p", "hi", Chat("old"), _ => throw new Exception("no notice"), _ => { }, CancellationToken.None);
        Assert.Equal("reply", result.FinalText);
        Assert.Single(runner.ResumeIds);
    }

    [Fact]
    public async Task A_timed_out_or_new_chat_run_is_never_retried()
    {
        var timedOut = new ScriptedRunner(new ChatRunResult(-1, "old", null, true));
        await ChatTurn.RunWithResumeFallbackAsync(timedOut, "/p", "hi", Chat("old"), _ => { }, _ => { }, CancellationToken.None);
        Assert.Single(timedOut.ResumeIds);

        var fresh = new ScriptedRunner(new ChatRunResult(1, null, null, false));
        await ChatTurn.RunWithResumeFallbackAsync(fresh, "/p", "hi", Chat(null), _ => { }, _ => { }, CancellationToken.None);
        Assert.Single(fresh.ResumeIds);
    }

    [Fact]
    public async Task A_cancelled_run_is_never_retried()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var runner = new ScriptedRunner(new ChatRunResult(-1, "old", null, false));
        await ChatTurn.RunWithResumeFallbackAsync(runner, "/p", "hi", Chat("old"), _ => { }, _ => { }, cts.Token);
        Assert.Single(runner.ResumeIds);
    }
}

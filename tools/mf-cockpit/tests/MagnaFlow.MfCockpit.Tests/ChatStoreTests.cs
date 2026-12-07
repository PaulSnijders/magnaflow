using MagnaFlow.MfCockpit.Chat;
using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Tests;

public class ChatStoreTests
{
    private sealed class ListLog : ICockpitLog
    {
        public List<string> Lines { get; } = [];
        public string Path => "";
        public void Append(string message) => Lines.Add(message);
    }

    [Fact]
    public void Save_then_load_round_trips_every_field()
    {
        using var project = new TempProject();
        var clock = new FakeClock();
        var store = new ChatStore(clock, new ListLog());

        var chat = store.New("abc123", "How does the worker pick a command?");
        chat.SessionId = "sess-1";
        chat.Messages.Add(ChatMessage.User("Context: page\n\nHow does the worker pick a command?"));
        chat.Messages.Add(ChatMessage.Notice("a notice"));
        chat.Messages.Add(ChatMessage.Agent("**reply**", timedOut: false, durationMs: 4200));
        chat.Messages.Add(ChatMessage.Agent(null, timedOut: true, durationMs: 300000));
        chat.Commands.Add("0007-x");
        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        store.Save(project.Root, chat);

        Assert.True(File.Exists(Path.Combine(project.Root, ".magnaflow", "chat", "abc123.json")));
        Assert.False(File.Exists(Path.Combine(project.Root, ".magnaflow", "chat", "abc123.json.tmp")));

        var loaded = new ChatStore(new FakeClock(), new ListLog()).Load(project.Root, "abc123");
        Assert.NotNull(loaded);
        Assert.Equal("abc123", loaded.Id);
        Assert.Equal("How does the worker pick a command?", loaded.Title);
        Assert.Equal("sess-1", loaded.SessionId);
        Assert.Equal(clock.UtcNow, loaded.Updated);
        Assert.Equal(4, loaded.Messages.Count);
        Assert.Equal("user", loaded.Messages[0].Role);
        Assert.StartsWith("Context: page", loaded.Messages[0].Text);
        Assert.Equal("notice", loaded.Messages[1].Role);
        Assert.Equal("**reply**", loaded.Messages[2].Markdown);
        Assert.Equal(4200, loaded.Messages[2].DurationMs);
        Assert.Null(loaded.Messages[3].Markdown);
        Assert.True(loaded.Messages[3].TimedOut);
        Assert.Equal(["0007-x"], loaded.Commands);
    }

    [Fact]
    public void Stored_json_uses_camel_case_and_keeps_a_null_agent_markdown()
    {
        using var project = new TempProject();
        var store = new ChatStore(new FakeClock(), new ListLog());
        var chat = store.New("c1", "hi");
        chat.Messages.Add(ChatMessage.User("hi"));
        chat.Messages.Add(ChatMessage.Agent(null, false, 10));
        store.Save(project.Root, chat);

        var json = File.ReadAllText(Path.Combine(ChatStore.Dir(project.Root), "c1.json"));
        Assert.Contains("\"sessionId\": null", json);
        Assert.Contains("\"markdown\": null", json);
        Assert.Contains("\"durationMs\": 10", json);
    }

    [Fact]
    public void List_is_newest_updated_first_and_skips_a_broken_file()
    {
        using var project = new TempProject();
        var clock = new FakeClock();
        var log = new ListLog();
        var store = new ChatStore(clock, log);

        store.Save(project.Root, store.New("older", "first"));
        clock.UtcNow = clock.UtcNow.AddHours(1);
        store.Save(project.Root, store.New("newer", "second"));
        File.WriteAllText(Path.Combine(ChatStore.Dir(project.Root), "broken.json"), "{ not json");

        var list = store.List(project.Root);

        Assert.Equal(["newer", "older"], list.Select(c => c.Id));
        Assert.Equal("second", list[0].Title);
        Assert.Contains(log.Lines, l => l.Contains("broken.json"));
    }

    [Fact]
    public void List_of_a_project_without_chats_is_empty()
    {
        using var project = new TempProject();
        Assert.Empty(new ChatStore(new FakeClock(), new ListLog()).List(project.Root));
    }

    [Fact]
    public void Title_is_cut_at_60_on_a_word_boundary_with_an_ellipsis()
    {
        var text = "Make the header on the settings page blue and also the footer of every page please";
        var title = ChatStore.MakeTitle(text);

        Assert.EndsWith("…", title);
        Assert.True(title.Length <= 61, title);
        Assert.Equal("Make the header on the settings page blue and also the…", title);
        Assert.Equal("short one", ChatStore.MakeTitle("  short\none  "));
        // A word that ends exactly at 60 is kept whole; one word longer than 60 is cut hard.
        Assert.Equal(new string('a', 60) + "…", ChatStore.MakeTitle(new string('a', 60) + " tail"));
        Assert.Equal(new string('a', 60) + "…", ChatStore.MakeTitle(new string('a', 70)));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("ABC")]
    [InlineData("a b")]
    [InlineData("")]
    [InlineData("a.json")]
    public void Malformed_chat_ids_are_refused(string id)
    {
        using var project = new TempProject();
        var store = new ChatStore(new FakeClock(), new ListLog());
        Assert.False(ChatStore.IsValidId(id));
        Assert.Null(store.Load(project.Root, id));
        Assert.Throws<ArgumentException>(() => store.Save(project.Root, new ChatRecord { Id = id }));
    }

    [Fact]
    public void A_64_character_id_is_valid_and_65_is_not()
    {
        Assert.True(ChatStore.IsValidId(new string('a', 64)));
        Assert.False(ChatStore.IsValidId(new string('a', 65)));
        Assert.True(ChatStore.IsValidId(ChatStore.NewId()));
    }
}

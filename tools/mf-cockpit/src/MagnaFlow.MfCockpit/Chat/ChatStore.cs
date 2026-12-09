using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>One stored chat (docs/specs/cockpit/chat.md#history). Mutable on purpose: an endpoint
/// loads it, appends to it and saves it back in one request.</summary>
public sealed class ChatRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? SessionId { get; set; }
    public DateTimeOffset Created { get; set; }
    public DateTimeOffset Updated { get; set; }
    public List<ChatMessage> Messages { get; set; } = [];
    public List<string> Commands { get; set; } = [];

    /// <summary>The agent profile a caller chose on the first message; null is the default.</summary>
    public string? Profile { get; set; }

    /// <summary>The label of the app that started the chat; null for the cockpit's own.</summary>
    public string? Client { get; set; }

    /// <summary>"committed" when the stored session ran in the committed view (a profile with
    /// `files: committed`); null when it ran in the project root. A session from the project root
    /// is never resumed in the view: its transcript holds what it read there.</summary>
    public string? SessionFiles { get; set; }
}

/// <summary>`{role: "user", text}`, `{role: "agent", markdown, timedOut, durationMs}` or
/// `{role: "notice", text}`.</summary>
public sealed class ChatMessage
{
    public string Role { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    // An agent message always carries markdown, also as null (a failed or timed-out reply).
    public string? Markdown { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TimedOut { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? DurationMs { get; set; }

    public static ChatMessage User(string text) => new() { Role = "user", Text = text };
    public static ChatMessage Notice(string text) => new() { Role = "notice", Text = text };
    public static ChatMessage Agent(string? markdown, bool timedOut, long durationMs) =>
        new() { Role = "agent", Markdown = markdown, TimedOut = timedOut, DurationMs = durationMs };
}

/// <summary>A sanitized entry of GET /api/projects/{name}/chats.</summary>
public sealed record ChatListItem(string Id, string Title, DateTimeOffset Updated, string? Client = null);

/// <summary>
/// The chat history (docs/specs/cockpit/chat.md#history): one machine-local JSON file per chat
/// under <c>&lt;projectRoot&gt;/.magnaflow/chat/</c> (gitignored by the scaffolder's
/// <c>.magnaflow/*</c>, never committed). The file is the only continuity, so a chat survives a
/// page reload and a cockpit restart. Every chatId is checked against <see cref="IsValidId"/>
/// before it is ever turned into a path.
/// </summary>
public sealed partial class ChatStore(IClock clock, ICockpitLog log)
{
    public const int TitleMax = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [GeneratedRegex("^[a-z0-9]{1,64}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? chatId) => chatId is not null && IdPattern().IsMatch(chatId);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static string Dir(string projectRoot) => Path.Combine(projectRoot, ".magnaflow", "chat");

    private static string PathFor(string projectRoot, string chatId)
    {
        if (!IsValidId(chatId))
            throw new ArgumentException($"malformed chat id: {chatId}");
        return Path.Combine(Dir(projectRoot), chatId + ".json");
    }

    /// <summary>A fresh, unsaved chat titled from the user's own typed text.</summary>
    public ChatRecord New(string chatId, string typedText)
    {
        var now = clock.UtcNow;
        return new ChatRecord { Id = chatId, Title = MakeTitle(typedText), Created = now, Updated = now };
    }

    /// <summary>Null for a malformed id, a missing file or one that does not parse.</summary>
    public ChatRecord? Load(string projectRoot, string? chatId)
    {
        if (!IsValidId(chatId))
            return null;
        var path = PathFor(projectRoot, chatId!);
        if (!File.Exists(path))
            return null;
        try
        {
            var chat = JsonSerializer.Deserialize<ChatRecord>(File.ReadAllText(path), Json);
            if (chat is null)
                return null;
            chat.Id = chatId!;
            chat.Messages ??= [];
            chat.Commands ??= [];
            return chat;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            log.Append($"chat: cannot read {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Newest <c>updated</c> first. A file that does not parse is skipped and logged.</summary>
    public IReadOnlyList<ChatListItem> List(string projectRoot)
    {
        var dir = Dir(projectRoot);
        if (!Directory.Exists(dir))
            return [];
        var items = new List<ChatListItem>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsValidId(id))
                continue;
            var chat = Load(projectRoot, id);
            if (chat is not null)
                items.Add(new ChatListItem(chat.Id, chat.Title, chat.Updated, chat.Client));
        }
        return items.OrderByDescending(i => i.Updated).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Removes the chat's file. False when there was none (or the id is malformed).</summary>
    public bool Delete(string projectRoot, string? chatId)
    {
        if (!IsValidId(chatId))
            return false;
        var path = PathFor(projectRoot, chatId!);
        if (!File.Exists(path))
            return false;
        File.Delete(path);
        return true;
    }

    /// <summary>Stamps <c>updated</c> and writes atomically: temp file, then rename over the
    /// target. Two tabs on one chat: the last write wins.</summary>
    public void Save(string projectRoot, ChatRecord chat)
    {
        var path = PathFor(projectRoot, chat.Id);
        chat.Updated = clock.UtcNow;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(chat, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Save that never throws: a failed save is logged, the reply is still delivered.</summary>
    public void TrySave(string projectRoot, ChatRecord chat)
    {
        try
        {
            Save(projectRoot, chat);
        }
        catch (Exception ex)
        {
            log.Append($"chat: cannot save chat {chat.Id} in {projectRoot}: {ex.Message}");
        }
    }

    /// <summary>The first user message as typed, on one line, cut to 60 characters on a word
    /// boundary with an ellipsis.</summary>
    public static string MakeTitle(string typedText)
    {
        var text = Regex.Replace(typedText ?? "", @"\s+", " ").Trim();
        if (text.Length <= TitleMax)
            return text;
        var cut = text[..TitleMax];
        var space = cut.LastIndexOf(' ');
        if (text[TitleMax] != ' ' && space > 0) // the cut is inside a word: back up to its start
            cut = cut[..space];
        return cut.TrimEnd() + "…";
    }
}

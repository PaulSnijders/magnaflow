using System.Text.Json;
using System.Text.RegularExpressions;

namespace MagnaFlow.MfCockpit.Chat;

/// <summary>
/// The readable frames of the chat stream (docs/specs/cockpit/chat.md "Stream contract"): what one
/// raw agent line means for a caller that does not know the agent's own output format. The one
/// place that reads Claude Code's stream-json for display; chat.html and an app's backend both
/// get `text` and `step` frames from here. One instance per request: it remembers the last text
/// it reported, so a `text` frame is only sent when the text changed.
/// <paramref name="workingDirectory"/> is the directory the agent runs in: a `Reading` step shows
/// a path inside it relative to it, so a caller's users do not see the machine's own path.
/// </summary>
public sealed partial class ChatFrames(string? workingDirectory = null)
{
    public const int StepArgumentMax = 80;

    private string? _lastText;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// Text: the reply text so far (the text blocks of this assistant message, joined by a line
    /// break), or null when the line has none or it is what was last reported.
    /// Step: one short line for the line's last tool call (chat.md#working-state), or null.
    /// A line that is not an assistant event, or not JSON at all, gives neither.
    /// </summary>
    public (string? Text, string? Step) Read(string line)
    {
        if (!line.TrimStart().StartsWith('{'))
            return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || !type.ValueEquals("assistant")
                || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                return (null, null);

            var texts = new List<string>();
            string? step = null;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("type", out var blockType))
                    continue;
                if (blockType.ValueEquals("text") && block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    texts.Add(t.GetString()!);
                else if (blockType.ValueEquals("tool_use"))
                    step = Step(block) ?? step;
            }

            string? text = texts.Count > 0 ? string.Join("\n", texts) : null;
            if (string.IsNullOrEmpty(text) || text == _lastText)
                text = null;
            else
                _lastText = text;
            return (text, step);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    /// <summary>The step wording of one raw agent line, for a reader that has no stream to
    /// follow (the command page's run line). The same function as <see cref="Read"/>'s Step.</summary>
    public static string? StepOf(string line, string? workingDirectory) =>
        new ChatFrames(workingDirectory).Read(line).Step;

    private string? Step(JsonElement toolUse)
    {
        var name = toolUse.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
        string Input(string key) =>
            toolUse.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object
            && input.TryGetProperty(key, out var value)
                ? value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ToString()
                : "";
        return name switch
        {
            "Read" => "Reading " + Cut(Relative(Input("file_path"), workingDirectory)),
            "Grep" => "Searching " + Cut(Input("pattern")),
            "Glob" => "Finding " + Cut(Input("pattern")),
            "Bash" => "Running " + Cut(Input("command")),
            "WebFetch" => "Fetching " + Cut(Input("url")),
            _ => Cut(name) is { Length: > 0 } other ? other : null,
        };
    }

    /// <summary><paramref name="path"/> relative to <paramref name="directory"/> with `/` as the
    /// separator when it lies inside it; otherwise as given. Compared as text (both separators,
    /// case-insensitive on Windows): the agent reports the path it resolved itself.</summary>
    public static string Relative(string path, string? directory)
    {
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(path))
            return path;
        static string Slashes(string p) => p.Replace('\\', '/');
        var root = Slashes(directory).TrimEnd('/') + "/";
        var full = Slashes(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root, comparison) || full.Length == root.Length)
            return path;
        var rest = full[root.Length..];
        return rest.Split('/').Contains("..") ? path : rest;
    }

    /// <summary>On one line, at most 80 characters, the last one an ellipsis when cut.</summary>
    private static string Cut(string value)
    {
        var text = Whitespace().Replace(value, " ").Trim();
        return text.Length > StepArgumentMax ? text[..(StepArgumentMax - 1)] + "…" : text;
    }
}

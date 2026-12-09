using System.Text.RegularExpressions;

namespace MagnaFlow.MfCockpit.Infrastructure;

/// <summary>One rendered diff line. Kind is meta, hunk, context, add, del or note; Old/New are the
/// line numbers on each side, null where that side has none. Text is without the leading
/// ' ', '+' or '-' and without a trailing carriage return, which Cr reports instead.</summary>
public sealed record GitDiffLine(string Kind, int? Old, int? New, string Text, bool Cr);

/// <summary>Lines holds at most the cap; Total is the real count.</summary>
public sealed record GitDiffResult(IReadOnlyList<GitDiffLine> Lines, int Total, bool Truncated)
{
    public static readonly GitDiffResult Empty = new([], 0, false);
}

/// <summary>One file's unified diff to numbered lines (docs/specs/cockpit/changes.md#diffs). No
/// git, no I/O.</summary>
public static partial class GitDiffParser
{
    public const int DefaultCap = 2000;

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")]
    private static partial Regex HunkHeader();

    public static GitDiffResult Parse(string diff, int cap = DefaultCap)
    {
        var lines = new List<GitDiffLine>();
        var total = 0;
        void Add(string kind, int? oldNo, int? newNo, string text)
        {
            total++;
            if (lines.Count >= cap)
                return;
            var cr = text.EndsWith('\r');
            lines.Add(new GitDiffLine(kind, oldNo, newNo, cr ? text[..^1] : text, cr));
        }

        // Inside a hunk the counts of its header decide where it ends, never what a line looks
        // like: a removed line "-- x" arrives as "--- x" and is still a removal.
        int oldNo = 0, newNo = 0, oldLeft = 0, newLeft = 0;
        foreach (var line in SplitLines(diff))
        {
            if (line.StartsWith('\\'))
            {
                Add("note", null, null, line);
                continue;
            }

            if (oldLeft > 0 || newLeft > 0)
            {
                var marker = line.Length > 0 ? line[0] : ' ';
                var text = line.Length > 0 ? line[1..] : "";
                if (marker == '+' && newLeft > 0)
                {
                    Add("add", null, newNo++, text);
                    newLeft--;
                }
                else if (marker == '-' && oldLeft > 0)
                {
                    Add("del", oldNo++, null, text);
                    oldLeft--;
                }
                else
                {
                    Add("context", oldNo++, newNo++, text);
                    oldLeft = Math.Max(0, oldLeft - 1);
                    newLeft = Math.Max(0, newLeft - 1);
                }
                continue;
            }

            var match = HunkHeader().Match(line);
            if (match.Success)
            {
                oldNo = int.Parse(match.Groups[1].Value);
                oldLeft = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 1;
                newNo = int.Parse(match.Groups[3].Value);
                newLeft = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 1;
                Add("hunk", null, null, line);
                continue;
            }

            Add("meta", null, null, line);
        }

        return new GitDiffResult(lines, total, total > lines.Count);
    }

    /// <summary>An untracked file has no diff in git: its content as added lines, numbered from 1,
    /// through the same cap.</summary>
    public static GitDiffResult FromAddedText(string content, int cap = DefaultCap)
    {
        var lines = new List<GitDiffLine>();
        var total = 0;
        foreach (var line in SplitLines(content))
        {
            total++;
            if (lines.Count >= cap)
                continue;
            var cr = line.EndsWith('\r');
            lines.Add(new GitDiffLine("add", null, total, cr ? line[..^1] : line, cr));
        }
        if (content.Length > 0 && !content.EndsWith('\n'))
        {
            total++;
            if (lines.Count < cap)
                lines.Add(new GitDiffLine("note", null, null, "\\ No newline at end of file", false));
        }
        return new GitDiffResult(lines, total, total > lines.Count);
    }

    /// <summary>Lines by "\n"; the empty piece after a final newline is no line.</summary>
    private static IEnumerable<string> SplitLines(string text)
    {
        if (text.Length == 0)
            yield break;
        var parts = text.Split('\n');
        var count = parts[^1].Length == 0 ? parts.Length - 1 : parts.Length;
        for (var i = 0; i < count; i++)
            yield return parts[i];
    }
}

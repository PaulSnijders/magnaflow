namespace MagnaFlow.MfCockpit.Infrastructure;

/// <summary>One row of the changes page (docs/specs/cockpit/changes.md): a path as git wrote it,
/// its status word, and the numstat counts where git has them (null for an untracked file and for
/// a binary one, which <see cref="Binary"/> marks).</summary>
public sealed record GitChangedFile(string Path, string Status, int? Added, int? Deleted, bool Binary);

/// <summary>Parsers for git's NUL-separated listings: no git, no I/O. `-z` means git neither
/// quotes nor escapes a path, so a path is taken exactly as it stands between two NULs.</summary>
public static class GitStatusParser
{
    public const string Untracked = "untracked";
    public const string Conflict = "conflict";
    public const string Deleted = "deleted";
    public const string Added = "added";
    public const string Modified = "modified";

    /// <summary>`git status --porcelain=v1 -z --untracked-files=all --no-renames`: entries
    /// `XY &lt;path&gt;`. Without rename detection an entry is always exactly one path.</summary>
    public static IReadOnlyList<(string Path, string Status)> ParseStatus(string output)
    {
        var entries = new List<(string, string)>();
        foreach (var entry in output.Split('\0'))
        {
            if (entry.Length < 4 || entry[2] != ' ')
                continue;
            entries.Add((entry[3..], StatusWord(entry[0], entry[1])));
        }
        return entries;
    }

    /// <summary>First match wins: untracked, conflict, deleted, added, else modified.</summary>
    public static string StatusWord(char x, char y)
    {
        if (x == '?' && y == '?') return Untracked;
        if (x == 'U' || y == 'U' || (x == 'A' && y == 'A') || (x == 'D' && y == 'D')) return Conflict;
        if (x == 'D' || y == 'D') return Deleted;
        if (x == 'A' || y == 'A') return Added;
        return Modified;
    }

    /// <summary>`--numstat -z --no-renames`: entries `added TAB deleted TAB path`; `-TAB-TAB` marks
    /// a binary file.</summary>
    public static IReadOnlyDictionary<string, (int? Added, int? Deleted, bool Binary)> ParseNumstat(string output)
    {
        var counts = new Dictionary<string, (int?, int?, bool)>(StringComparer.Ordinal);
        foreach (var entry in output.Split('\0'))
        {
            var parts = entry.TrimStart('\n').Split('\t', 3);
            if (parts.Length < 3 || parts[2].Length == 0)
                continue;
            if (parts[0] == "-" && parts[1] == "-")
                counts[parts[2]] = (null, null, true);
            else if (int.TryParse(parts[0], out var added) && int.TryParse(parts[1], out var deleted))
                counts[parts[2]] = (added, deleted, false);
        }
        return counts;
    }

    /// <summary>`--name-status -z --no-renames`: a status letter and a path, each NUL-terminated.
    /// A commit's files are added, deleted or modified; nothing else exists there.</summary>
    public static IReadOnlyList<(string Path, string Status)> ParseNameStatus(string output)
    {
        var parts = output.Split('\0');
        var entries = new List<(string, string)>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var letter = parts[i].Trim();
            if (letter.Length == 0 || parts[i + 1].Length == 0)
                continue;
            entries.Add((parts[i + 1], letter[0] switch { 'A' => Added, 'D' => Deleted, _ => Modified }));
        }
        return entries;
    }

    /// <summary>Joins a listing with its counts, sorted by path (ordinal).</summary>
    public static IReadOnlyList<GitChangedFile> Join(
        IReadOnlyList<(string Path, string Status)> entries,
        IReadOnlyDictionary<string, (int? Added, int? Deleted, bool Binary)> counts) =>
        entries
            .Select(e => counts.TryGetValue(e.Path, out var c) && e.Status != Untracked
                ? new GitChangedFile(e.Path, e.Status, c.Added, c.Deleted, c.Binary)
                : new GitChangedFile(e.Path, e.Status, null, null, false))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();
}

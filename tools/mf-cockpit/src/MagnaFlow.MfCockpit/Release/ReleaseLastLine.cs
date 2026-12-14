namespace MagnaFlow.MfCockpit.Release;

/// <summary>
/// A step's `lastLine` (docs/specs/concepts/release.md#endpoint): the last non-empty line of the
/// newest run block of the action log that does not start with `===`. The newest block is everything
/// after the last `=== action ` header (the whole tail when the header fell out of it). While the
/// step is pending, a block that already has its result line belongs to the previous run: null.
/// mf-worker writes the header at the start and each output line as it arrives (AutoFlush), so a
/// running step shows its progress here.
/// </summary>
public static class ReleaseLastLine
{
    public static string? From(IReadOnlyList<string> lines, bool pending)
    {
        var start = 0;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].StartsWith("=== action ", StringComparison.Ordinal))
            {
                start = i + 1;
                break;
            }
        }
        string? last = null;
        for (var i = start; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("=== result:", StringComparison.Ordinal) && pending)
                return null;
            if (line.StartsWith("===", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line))
                continue;
            last = line.TrimEnd();
        }
        return last;
    }
}

namespace MagnaFlow.MfWatch.Watch;

/// <summary>
/// The successor rule of branch follow (docs/specs/watch/mf-watch.md#branch-follow), as pure
/// logic: no git, no I/O. A successor has the same name shape as the branch that is gone (equal
/// non-digit runs in the same positions) and later numbers (digit runs compared as numbers, left
/// to right). `fase10` to `fase11`, `week49-2` to `week50-1`; never `fase11-fix`, `Fase11` or
/// `dependabot/…`.
/// </summary>
public static class BranchSuccessor
{
    /// <summary>Every candidate that is later than <paramref name="gone"/>, in ordinal order.
    /// Exactly one is the successor; none or several means mf-watch stays where it is (it does not
    /// guess the nearest: a leftover `week49-3` next to the real `week50-1` would win).</summary>
    public static IReadOnlyList<string> Later(string gone, IEnumerable<string> candidates)
    {
        var goneRuns = Split(gone);
        if (!goneRuns.Any(r => r.IsDigits))
            return []; // a name without a digit has no successor

        return candidates
            .Distinct(StringComparer.Ordinal)
            .Where(c => IsLater(goneRuns, Split(c)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsLater(List<(bool IsDigits, string Text)> gone, List<(bool IsDigits, string Text)> candidate)
    {
        if (gone.Count != candidate.Count)
            return false;

        var order = 0; // the first digit run that differs decides
        for (var i = 0; i < gone.Count; i++)
        {
            if (gone[i].IsDigits != candidate[i].IsDigits)
                return false;
            if (!gone[i].IsDigits)
            {
                if (!string.Equals(gone[i].Text, candidate[i].Text, StringComparison.Ordinal))
                    return false;
            }
            else if (order == 0)
            {
                order = CompareNumbers(candidate[i].Text, gone[i].Text);
            }
        }
        return order > 0;
    }

    /// <summary>Compares two digit runs as numbers without parsing them, so a run of any length
    /// works: leading zeros dropped, then the longer one is greater, then ordinal.</summary>
    private static int CompareNumbers(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    /// <summary>Runs of ASCII digits and runs of anything else, in order.</summary>
    private static List<(bool IsDigits, string Text)> Split(string name)
    {
        var runs = new List<(bool, string)>();
        var start = 0;
        for (var i = 1; i <= name.Length; i++)
        {
            if (i == name.Length || char.IsAsciiDigit(name[i]) != char.IsAsciiDigit(name[start]))
            {
                runs.Add((char.IsAsciiDigit(name[start]), name[start..i]));
                start = i;
            }
        }
        return runs;
    }
}

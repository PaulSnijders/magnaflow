using System.Text.RegularExpressions;

namespace MagnaFlow.MfCockpit.Config;

/// <summary>
/// Spec kit versions for the index page's spec kit card (docs/specs/cockpit/index.md#kit). File
/// reads only: the latest from the first line of the kit master's KIT.md, the installed one from
/// the stamp comment near the top of a project's docs/specs/README.md.
/// </summary>
public static partial class KitVersion
{
    /// <summary>How many lines of README.md are searched for the stamp.</summary>
    public const int StampLines = 10;

    [GeneratedRegex(@"^#\s*spec-kit\s*[—–-]+\s*version\s+(\S+)\s*$")]
    private static partial Regex KitLine();

    [GeneratedRegex(@"(?:spec-kit|mf-spec kit) version:\s*([0-9][0-9.]*[0-9]|[0-9])")]
    private static partial Regex Stamp();

    /// <summary>The version on the first line of `KIT.md` in <paramref name="specKitDir"/>; null
    /// when unset, missing or not in the `# spec-kit — version X` form.</summary>
    public static string? Latest(string? specKitDir)
    {
        if (string.IsNullOrWhiteSpace(specKitDir))
            return null;
        try
        {
            var path = Path.Combine(specKitDir, "KIT.md");
            if (!File.Exists(path))
                return null;
            var first = File.ReadLines(path).FirstOrDefault();
            var m = first is null ? null : KitLine().Match(first.Trim());
            return m is { Success: true } ? m.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The installed version from the `spec-kit version: X` (or older `mf-spec kit
    /// version: X`) comment in the first lines of `docs/specs/README.md`; null when absent.</summary>
    public static string? Installed(string projectRoot)
    {
        try
        {
            var path = Path.Combine(projectRoot, "docs", "specs", "README.md");
            if (!File.Exists(path))
                return null;
            foreach (var line in File.ReadLines(path).Take(StampLines))
            {
                var m = Stamp().Match(line);
                if (m.Success)
                    return m.Groups[1].Value;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="installed"/> is lower than <paramref name="latest"/>,
    /// compared numerically per dot-separated part (a missing part is 0, so `1.10 &gt; 1.9`).
    /// Either side null or a part that is not a number: not behind.</summary>
    public static bool IsBehind(string? installed, string? latest)
    {
        var a = Parse(installed);
        var b = Parse(latest);
        if (a is null || b is null)
            return false;
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y)
                return x < y;
        }
        return false;
    }

    private static long[]? Parse(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return null;
        var parts = version.Split('.');
        var result = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!long.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out result[i]))
                return null;
        return result;
    }
}

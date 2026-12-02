using MagnaFlow.MfCockpit.Models;

namespace MagnaFlow.MfCockpit.Prompts;

/// <summary>The index's Status column (docs/specs/cockpit/index.md "Projects table"): one state for
/// the whole lane. The first that holds wins — questions (the one state waiting on the human) >
/// running > ready > draft > the Latest item's own status (done / aborted / malformed). Null for an
/// empty lane.</summary>
public static class ProjectIndicator
{
    public static string? Of(CommandCounts counts, LatestCommand? latest)
    {
        if (counts.Questions > 0) return "questions";
        if (counts.Running > 0) return "running";
        if (counts.Ready > 0) return "ready";
        if (counts.Draft > 0) return "draft";
        return latest?.Status;
    }
}

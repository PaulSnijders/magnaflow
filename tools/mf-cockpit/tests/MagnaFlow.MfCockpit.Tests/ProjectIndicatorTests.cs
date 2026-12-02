using MagnaFlow.MfCockpit.Models;
using MagnaFlow.MfCockpit.Prompts;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The index's Status column (docs/specs/cockpit/index.md "Projects table"): first that
/// holds wins — questions > running > ready > draft > the Latest item's own status.</summary>
public class ProjectIndicatorTests
{
    private static CommandCounts Counts(int draft = 0, int ready = 0, int running = 0, int questions = 0,
        int done = 0, int aborted = 0, int malformed = 0) =>
        new(draft, ready, running, questions, done, aborted, malformed);

    private static LatestCommand Latest(string status) => new("0009", "Latest", status);

    [Fact]
    public void Questions_beats_running() =>
        Assert.Equal("questions", ProjectIndicator.Of(Counts(running: 1, questions: 1, ready: 1, draft: 1), Latest("running")));

    [Fact]
    public void Running_beats_ready() =>
        Assert.Equal("running", ProjectIndicator.Of(Counts(running: 1, ready: 2, draft: 1), Latest("ready")));

    [Fact]
    public void Ready_beats_draft() =>
        Assert.Equal("ready", ProjectIndicator.Of(Counts(ready: 1, draft: 3), Latest("draft")));

    [Fact]
    public void Draft_beats_done() =>
        Assert.Equal("draft", ProjectIndicator.Of(Counts(draft: 1, done: 5), Latest("done")));

    [Fact]
    public void All_done_is_done() =>
        Assert.Equal("done", ProjectIndicator.Of(Counts(done: 4), Latest("done")));

    [Fact]
    public void Latest_aborted_with_no_open_items_is_aborted() =>
        Assert.Equal("aborted", ProjectIndicator.Of(Counts(done: 3, aborted: 1), Latest("aborted")));

    [Fact]
    public void Malformed_latest_is_malformed() =>
        Assert.Equal("malformed", ProjectIndicator.Of(Counts(done: 3, malformed: 1), Latest("malformed")));

    [Fact]
    public void Empty_lane_is_null() =>
        Assert.Null(ProjectIndicator.Of(Counts(), null));
}

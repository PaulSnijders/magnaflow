using MagnaFlow.MfCockpit.Release;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>A release step's `lastLine` (docs/specs/concepts/release.md#endpoint).</summary>
public class ReleaseLastLineTests
{
    private static readonly string[] TwoRuns =
    [
        "=== action prepare (manual) — 2026-12-14T09:00:00 ===",
        "[3s] old run",
        "=== result: ok — 3s ===",
        "=== action prepare (manual) — 2026-12-14T10:02:11 ===",
        "[5s] built",
        "[12s] migrated",
        "",
        "=== result: failed (exit 1) — 42s ===",
    ];

    [Fact]
    public void The_newest_block_only_and_its_marker_lines_skipped() =>
        Assert.Equal("[12s] migrated", ReleaseLastLine.From(TwoRuns, pending: false));

    [Fact]
    public void Pending_after_a_result_line_is_null_the_new_run_has_not_started() =>
        Assert.Null(ReleaseLastLine.From(TwoRuns, pending: true));

    [Fact]
    public void Pending_while_the_run_writes_shows_its_latest_line() =>
        Assert.Equal("[5s] built", ReleaseLastLine.From(TwoRuns[..5], pending: true));

    [Fact]
    public void A_block_with_only_markers_or_an_empty_log_is_null()
    {
        Assert.Null(ReleaseLastLine.From([], pending: false));
        Assert.Null(ReleaseLastLine.From(["=== action prepare (manual) — 2026-12-14T10:02:11 ===", "=== result: ok — 0s ==="], pending: false));
    }

    [Fact]
    public void A_tail_without_a_header_is_one_block() =>
        Assert.Equal("[90s] still going", ReleaseLastLine.From(["[89s] x", "[90s] still going"], pending: true));
}

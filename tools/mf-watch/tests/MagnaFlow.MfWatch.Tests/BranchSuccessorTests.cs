using MagnaFlow.MfWatch.Watch;

namespace MagnaFlow.MfWatch.Tests;

/// <summary>The successor rule (docs/specs/watch/mf-watch.md#branch-follow).</summary>
public class BranchSuccessorTests
{
    [Theory]
    [InlineData("fase10", "main fase9 fase11 dependabot/nuget/Foo-1.2.3", "fase11")]
    [InlineData("fase9", "fase10", "fase10")]
    [InlineData("week49-2", "week49-1 week50-1", "week50-1")]
    [InlineData("week49-1", "week49-2", "week49-2")]
    [InlineData("fase10", "fase11 fase12", "fase11 fase12")] // several: no guessing
    [InlineData("fase10", "fase11-fix Fase11 feature/fase11", "")]
    [InlineData("main", "main2", "")] // no digit, no successor
    [InlineData("week52-1", "week01-1", "")] // numbers that start over are not later
    [InlineData("week05", "week5 week06", "week06")] // leading zeros do not count
    [InlineData("fase10", "fase10", "")]
    [InlineData("v1.2", "v1.10 v0.9", "v1.10")]
    public void Later_candidates(string gone, string remote, string expected)
    {
        var later = BranchSuccessor.Later(gone, remote.Split(' '));

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), later);
    }

    [Fact]
    public void A_digit_run_of_any_length_does_not_throw()
    {
        var big = new string('9', 30);
        var bigger = "1" + new string('0', 30);

        Assert.Equal([$"fase{bigger}"], BranchSuccessor.Later($"fase{big}", [$"fase{bigger}", "fase1"]));
        Assert.Empty(BranchSuccessor.Later($"fase{bigger}", [$"fase{big}"]));
    }
}

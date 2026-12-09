using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The changes page's list parsers (docs/specs/cockpit/changes.md#working-tree).</summary>
public class GitStatusParserTests
{
    [Theory]
    [InlineData(" M", "modified")]
    [InlineData("M ", "modified")]
    [InlineData("MM", "modified")]
    [InlineData("T ", "modified")]
    [InlineData("A ", "added")]
    [InlineData("AM", "added")]
    [InlineData(" D", "deleted")]
    [InlineData("D ", "deleted")]
    [InlineData("AD", "deleted")]
    [InlineData("??", "untracked")]
    [InlineData("UU", "conflict")]
    [InlineData("AU", "conflict")]
    [InlineData("UD", "conflict")]
    [InlineData("DU", "conflict")]
    [InlineData("AA", "conflict")]
    [InlineData("DD", "conflict")]
    public void Status_word_first_match_wins(string xy, string expected)
    {
        var entry = Assert.Single(GitStatusParser.ParseStatus($"{xy} file.txt\0"));
        Assert.Equal(("file.txt", expected), entry);
    }

    [Fact]
    public void Paths_come_through_unchanged()
    {
        var output = " M with space.txt\0?? a -> b.txt\0A  docs/ünïcødé/日本語.md\0 M \"quoted\".txt\0";

        var entries = GitStatusParser.ParseStatus(output);

        Assert.Equal(
            [("with space.txt", "modified"), ("a -> b.txt", "untracked"), ("docs/ünïcødé/日本語.md", "added"), ("\"quoted\".txt", "modified")],
            entries);
    }

    [Fact]
    public void Empty_output_is_no_entries()
    {
        Assert.Empty(GitStatusParser.ParseStatus(""));
    }

    [Fact]
    public void Numstat_counts_and_binary_marker()
    {
        var counts = GitStatusParser.ParseNumstat("3\t1\tsrc/a b.cs\0-\t-\tlogo.png\0" + "0\t7\tgone.txt\0");

        Assert.Equal((3, 1, false), counts["src/a b.cs"]);
        Assert.Equal((null, null, true), counts["logo.png"]);
        Assert.Equal((0, 7, false), counts["gone.txt"]);
    }

    [Fact]
    public void Name_status_maps_letters_to_words()
    {
        var entries = GitStatusParser.ParseNameStatus("M\0a.txt\0A\0new file.txt\0D\0old.txt\0");

        Assert.Equal([("a.txt", "modified"), ("new file.txt", "added"), ("old.txt", "deleted")], entries);
    }

    [Fact]
    public void Join_sorts_by_path_and_leaves_untracked_without_counts()
    {
        var files = GitStatusParser.Join(
            [("z.txt", "modified"), ("a/new.txt", "untracked"), ("B.txt", "deleted")],
            GitStatusParser.ParseNumstat("1\t2\tz.txt\0" + "0\t4\tB.txt\0"));

        Assert.Equal(["B.txt", "a/new.txt", "z.txt"], files.Select(f => f.Path));
        Assert.Equal(new GitChangedFile("a/new.txt", "untracked", null, null, false), files[1]);
        Assert.Equal(new GitChangedFile("z.txt", "modified", 1, 2, false), files[2]);
    }
}

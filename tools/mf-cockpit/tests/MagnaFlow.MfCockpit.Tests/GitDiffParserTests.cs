using MagnaFlow.MfCockpit.Infrastructure;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>One file's unified diff to numbered lines (docs/specs/cockpit/changes.md#diffs).</summary>
public class GitDiffParserTests
{
    private const string Header =
        "diff --git a/f.txt b/f.txt\nindex 1111111..2222222 100644\n--- a/f.txt\n+++ b/f.txt\n";

    private static string[] Shape(GitDiffResult r) =>
        r.Lines.Select(l => $"{l.Kind}|{l.Old?.ToString() ?? "-"}|{l.New?.ToString() ?? "-"}|{l.Text}").ToArray();

    [Fact]
    public void Two_hunks_number_both_sides()
    {
        var diff = Header +
            "@@ -1,3 +1,4 @@\n one\n-two\n+TWO\n+two and a half\n three\n" +
            "@@ -10,2 +11,2 @@ void Foo()\n ten\n-eleven\n+ELEVEN\n";

        var result = GitDiffParser.Parse(diff);

        Assert.Equal(
        [
            "meta|-|-|diff --git a/f.txt b/f.txt",
            "meta|-|-|index 1111111..2222222 100644",
            "meta|-|-|--- a/f.txt",
            "meta|-|-|+++ b/f.txt",
            "hunk|-|-|@@ -1,3 +1,4 @@",
            "context|1|1|one",
            "del|2|-|two",
            "add|-|2|TWO",
            "add|-|3|two and a half",
            "context|3|4|three",
            "hunk|-|-|@@ -10,2 +11,2 @@ void Foo()",
            "context|10|11|ten",
            "del|11|-|eleven",
            "add|-|12|ELEVEN",
        ], Shape(result));
        Assert.Equal(14, result.Total);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void A_hunk_header_without_counts_means_one_line()
    {
        var result = GitDiffParser.Parse(Header + "@@ -1 +1 @@\n-old\n+new\n");

        Assert.Equal(["hunk|-|-|@@ -1 +1 @@", "del|1|-|old", "add|-|1|new"], Shape(result)[4..]);
    }

    [Fact]
    public void Lines_that_look_like_file_headers_stay_del_and_add()
    {
        // A removed line "-- x" arrives as "--- x", an added "++ y" as "+++ y".
        var result = GitDiffParser.Parse(Header + "@@ -1,2 +1,2 @@\n--- x\n+++ y\n keep\n");

        Assert.Equal(["del|1|-|-- x", "add|-|1|++ y", "context|2|2|keep"], Shape(result)[5..]);
    }

    [Fact]
    public void No_newline_marker_is_a_note_and_consumes_no_count()
    {
        var result = GitDiffParser.Parse(Header + "@@ -1 +1 @@\n-old\n\\ No newline at end of file\n+new\n\\ No newline at end of file\n");

        Assert.Equal(
        [
            "del|1|-|old",
            "note|-|-|\\ No newline at end of file",
            "add|-|1|new",
            "note|-|-|\\ No newline at end of file",
        ], Shape(result)[5..]);
    }

    [Fact]
    public void A_mode_only_change_is_meta_lines_without_a_hunk()
    {
        var result = GitDiffParser.Parse("diff --git a/run.sh b/run.sh\nold mode 100644\nnew mode 100755\n");

        Assert.Equal(
            ["meta|-|-|diff --git a/run.sh b/run.sh", "meta|-|-|old mode 100644", "meta|-|-|new mode 100755"],
            Shape(result));
    }

    [Fact]
    public void A_binary_file_is_meta_lines()
    {
        var result = GitDiffParser.Parse(
            "diff --git a/logo.png b/logo.png\nindex 1111111..2222222 100644\nBinary files a/logo.png and b/logo.png differ\n");

        Assert.All(result.Lines, l => Assert.Equal("meta", l.Kind));
        Assert.Equal("Binary files a/logo.png and b/logo.png differ", result.Lines[^1].Text);
    }

    [Fact]
    public void A_new_file_has_only_new_numbers()
    {
        var result = GitDiffParser.Parse(
            "diff --git a/n.txt b/n.txt\nnew file mode 100644\nindex 0000000..2222222\n--- /dev/null\n+++ b/n.txt\n@@ -0,0 +1,2 @@\n+a\n+b\n");

        Assert.Equal(["hunk|-|-|@@ -0,0 +1,2 @@", "add|-|1|a", "add|-|2|b"], Shape(result)[5..]);
    }

    [Fact]
    public void A_deleted_file_has_only_old_numbers()
    {
        var result = GitDiffParser.Parse(
            "diff --git a/d.txt b/d.txt\ndeleted file mode 100644\nindex 1111111..0000000\n--- a/d.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-a\n-b\n");

        Assert.Equal(["hunk|-|-|@@ -1,2 +0,0 @@", "del|1|-|a", "del|2|-|b"], Shape(result)[5..]);
    }

    [Fact]
    public void A_carriage_return_is_flagged_and_stripped()
    {
        var result = GitDiffParser.Parse(Header + "@@ -1,2 +1,2 @@\n-one\n+one\r\n same\n");

        var del = result.Lines[5];
        var add = result.Lines[6];
        Assert.Equal(("one", false), (del.Text, del.Cr));
        Assert.Equal(("one", true), (add.Text, add.Cr));
        Assert.False(result.Lines[7].Cr);
    }

    [Fact]
    public void The_cap_keeps_the_first_lines_and_reports_the_real_total()
    {
        var body = string.Concat(Enumerable.Range(1, 3000).Select(i => $"+line {i}\n"));
        var result = GitDiffParser.Parse("diff --git a/n b/n\n--- /dev/null\n+++ b/n\n@@ -0,0 +1,3000 @@\n" + body);

        Assert.Equal(2000, result.Lines.Count);
        Assert.Equal(3004, result.Total);
        Assert.True(result.Truncated);
        Assert.Equal("line 1996", result.Lines[^1].Text);
    }

    [Fact]
    public void Empty_input_is_zero_lines()
    {
        var result = GitDiffParser.Parse("");

        Assert.Empty(result.Lines);
        Assert.Equal(0, result.Total);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Untracked_content_becomes_added_lines()
    {
        var result = GitDiffParser.FromAddedText("first\r\nsecond\n");

        Assert.Equal(["add|-|1|first", "add|-|2|second"], Shape(result));
        Assert.True(result.Lines[0].Cr);
        Assert.Equal(2, result.Total);
    }

    [Fact]
    public void Untracked_content_without_final_newline_says_so_and_is_capped()
    {
        var result = GitDiffParser.FromAddedText("only");
        Assert.Equal(["add|-|1|only", "note|-|-|\\ No newline at end of file"], Shape(result));

        var big = GitDiffParser.FromAddedText(string.Concat(Enumerable.Range(1, 2500).Select(i => $"{i}\n")));
        Assert.Equal(2000, big.Lines.Count);
        Assert.Equal(2500, big.Total);
        Assert.True(big.Truncated);
    }
}

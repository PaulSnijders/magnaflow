using MagnaFlow.MfCockpit.Config;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The spec kit card's version reading (docs/specs/cockpit/index.md#kit).</summary>
public class KitVersionTests : IDisposable
{
    private readonly TempProject _project = new();

    public void Dispose() => _project.Dispose();

    private void WriteReadme(string content) => _project.WriteFile("docs/specs/README.md", content);

    [Fact]
    public void The_spec_kit_stamp_is_read()
    {
        WriteReadme("# Specs — conventions\n\n<!-- spec-kit version: 1.6 — do not edit; used by the update prompt -->\n");
        Assert.Equal("1.6", KitVersion.Installed(_project.Root));
    }

    [Fact]
    public void The_older_mf_spec_stamp_is_read()
    {
        WriteReadme("# Specs\n<!-- mf-spec kit version: 1.2 -->\n");
        Assert.Equal("1.2", KitVersion.Installed(_project.Root));
    }

    [Fact]
    public void No_stamp_or_no_readme_is_null()
    {
        Assert.Null(KitVersion.Installed(_project.Root));
        WriteReadme("# Specs\n\nNothing here.\n");
        Assert.Null(KitVersion.Installed(_project.Root));
    }

    [Fact]
    public void A_stamp_below_the_first_lines_is_not_read()
    {
        WriteReadme(string.Concat(Enumerable.Repeat("line\n", KitVersion.StampLines)) + "<!-- spec-kit version: 1.6 -->\n");
        Assert.Null(KitVersion.Installed(_project.Root));
    }

    [Theory]
    [InlineData("1.9", "1.10", true)]
    [InlineData("1.10", "1.9", false)]
    [InlineData("1.8", "1.8", false)]
    [InlineData("1.8", "1.8.0", false)]
    [InlineData("1.8", "1.8.1", true)]
    [InlineData("1.6", "2", true)]
    [InlineData(null, "1.8", false)]
    [InlineData("1.8", null, false)]
    [InlineData("1.x", "1.8", false)]
    public void Behind_compares_numerically_per_part(string? installed, string? latest, bool behind) =>
        Assert.Equal(behind, KitVersion.IsBehind(installed, latest));

    [Fact]
    public void Latest_comes_from_the_first_line_of_KIT_md()
    {
        _project.WriteFile("KIT.md", "# spec-kit — version 1.8\n\nA self-contained copy.\n");
        Assert.Equal("1.8", KitVersion.Latest(_project.Root));
    }

    [Fact]
    public void Latest_is_null_when_unset_missing_or_unparsable()
    {
        Assert.Null(KitVersion.Latest(null));
        Assert.Null(KitVersion.Latest(""));
        Assert.Null(KitVersion.Latest(_project.Root));
        _project.WriteFile("KIT.md", "# Some kit\n\nspec-kit — version 1.8\n");
        Assert.Null(KitVersion.Latest(_project.Root));
    }
}

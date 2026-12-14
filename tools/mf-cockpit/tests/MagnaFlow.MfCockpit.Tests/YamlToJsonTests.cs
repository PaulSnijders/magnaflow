using MagnaFlow.MfCockpit.Config;
using YamlDotNet.RepresentationModel;

namespace MagnaFlow.MfCockpit.Tests;

/// <summary>The YAML 1.2 core-schema conversion behind GET /api/projects/{name}/apps/{key}
/// (docs/specs/concepts/machine-config.md#apps).</summary>
public class YamlToJsonTests
{
    private static string Json(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return YamlToJson.Convert(stream.Documents[0].RootNode)!.ToJsonString();
    }

    /// <summary>The JSON of one value, written as `v: &lt;yaml&gt;`.</summary>
    private static string Value(string yaml) => Json($"v: {yaml}\n")[5..^1];

    [Theory]
    [InlineData("true", "true")]
    [InlineData("True", "true")]
    [InlineData("TRUE", "true")]
    [InlineData("false", "false")]
    [InlineData("FALSE", "false")]
    [InlineData("~", "null")]
    [InlineData("null", "null")]
    [InlineData("NULL", "null")]
    [InlineData("", "null")]
    [InlineData("42", "42")]
    [InlineData("-7", "-7")]
    [InlineData("+5", "5")]
    [InlineData("007", "7")]
    [InlineData("0x1F", "31")]
    [InlineData("0o17", "15")]
    [InlineData("1.5", "1.5")]
    [InlineData("1e3", "1000")]
    [InlineData(".5", "0.5")]
    [InlineData("9223372036854775807", "9223372036854775807")]
    public void Plain_scalars_are_typed(string yaml, string json) => Assert.Equal(json, Value(yaml));

    [Theory]
    [InlineData("\"true\"", "\"true\"")]
    [InlineData("'1'", "\"1\"")]
    [InlineData("\"\"", "\"\"")]
    [InlineData("'~'", "\"~\"")]
    [InlineData(".inf", "\".inf\"")]
    [InlineData("-.inf", "\"-.inf\"")]
    [InlineData(".nan", "\".nan\"")]
    [InlineData("12345678901234567890", "\"12345678901234567890\"")]
    [InlineData("0xFFFFFFFFFFFFFFFF", "\"0xFFFFFFFFFFFFFFFF\"")]
    [InlineData("1e999", "\"1e999\"")]
    [InlineData("yes", "\"yes\"")]
    [InlineData("-0x1F", "\"-0x1F\"")]
    [InlineData("1.2.3", "\"1.2.3\"")]
    [InlineData("standaard", "\"standaard\"")]
    public void Everything_else_is_a_string(string yaml, string json) => Assert.Equal(json, Value(yaml));

    [Fact]
    public void Block_scalars_are_strings()
    {
        Assert.Equal("""{"a":"true\n","b":"1\n"}""", Json("a: |\n  true\nb: >\n  1\n"));
    }

    [Fact]
    public void Explicit_tags_are_ignored()
    {
        Assert.Equal("""{"a":1,"b":true}""", Json("a: !!str 1\nb: !foo true\n"));
    }

    [Fact]
    public void Maps_in_lists_in_maps_keep_their_order_and_types()
    {
        Assert.Equal(
            """{"z":[{"b":1,"a":[true,"x",null]},[2]],"a":{"c":{"d":false}}}""",
            Json("z:\n  - b: 1\n    a: [true, x, ~]\n  - [2]\na:\n  c: { d: false }\n"));
    }

    [Fact]
    public void Keys_are_their_text()
    {
        Assert.Equal("""{"1":"a","true":"b","null":"c"}""", Json("1: a\ntrue: b\nnull: c\n"));
    }

    [Fact]
    public void Aliases_are_followed()
    {
        Assert.Equal("""{"base":{"x":1},"copy":{"x":1}}""", Json("base: &b { x: 1 }\ncopy: *b\n"));
    }

    [Fact]
    public void A_key_that_is_not_a_scalar_throws()
    {
        Assert.Throws<YamlToJsonException>(() => Json("? [a]\n: 1\n"));
    }
}

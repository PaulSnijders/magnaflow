using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace MagnaFlow.MfCockpit.Config;

/// <summary>A YAML node turned into JSON by the YAML 1.2 core schema (docs/specs/concepts/machine-config.md#apps),
/// for GET /api/projects/{name}/apps/{key}. Only plain scalars are typed; every quoted or block scalar is a
/// string. Explicit tags are ignored. Aliases are already resolved by <see cref="YamlStream"/>. Key order is
/// kept. A mapping key that is not a scalar throws <see cref="YamlToJsonException"/>.</summary>
public static partial class YamlToJson
{
    public static JsonNode? Convert(YamlNode node, string path = "") => node switch
    {
        YamlMappingNode map => ConvertMapping(map, path),
        YamlSequenceNode seq => ConvertSequence(seq, path),
        YamlScalarNode scalar => ConvertScalar(scalar),
        _ => throw new YamlToJsonException($"{Describe(path)} has an unsupported node"),
    };

    private static JsonObject ConvertMapping(YamlMappingNode map, string path)
    {
        var obj = new JsonObject();
        foreach (var (k, v) in map.Children)
        {
            if (k is not YamlScalarNode keyScalar)
                throw new YamlToJsonException($"{Describe(path)} has a key that is not a scalar");
            var key = keyScalar.Value ?? "";
            var childPath = path.Length == 0 ? key : $"{path}.{key}";
            if (obj.ContainsKey(key))
                throw new YamlToJsonException($"{Describe(path)} has a duplicate key '{key}'");
            obj[key] = Convert(v, childPath);
        }
        return obj;
    }

    private static JsonArray ConvertSequence(YamlSequenceNode seq, string path)
    {
        var arr = new JsonArray();
        var i = 0;
        foreach (var item in seq.Children)
            arr.Add(Convert(item, $"{path}[{i++}]"));
        return arr;
    }

    /// <summary>The value of one scalar: typed only when it is plain (unquoted, not a block scalar).</summary>
    public static JsonNode? ConvertScalar(YamlScalarNode scalar)
    {
        var text = scalar.Value ?? "";
        if (scalar.Style != ScalarStyle.Plain)
            return JsonValue.Create(text);

        switch (text)
        {
            case "true" or "True" or "TRUE": return JsonValue.Create(true);
            case "false" or "False" or "FALSE": return JsonValue.Create(false);
            case "" or "~" or "null" or "Null" or "NULL": return null;
        }

        if (DecimalInt().IsMatch(text))
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)
                ? JsonValue.Create(l) : JsonValue.Create(text);
        if (OctalInt().IsMatch(text))
            return TryParseBase(text[2..], 8, out var o) ? JsonValue.Create(o) : JsonValue.Create(text);
        if (HexInt().IsMatch(text))
            return long.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var h) && h >= 0
                ? JsonValue.Create(h) : JsonValue.Create(text);
        if (Float().IsMatch(text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && double.IsFinite(d))
            return JsonValue.Create(d);

        return JsonValue.Create(text);
    }

    private static bool TryParseBase(string digits, int radix, out long value)
    {
        value = 0;
        foreach (var c in digits)
        {
            var digit = c - '0';
            if (value > (long.MaxValue - digit) / radix)
                return false;
            value = value * radix + digit;
        }
        return true;
    }

    private static string Describe(string path) => path.Length == 0 ? "the value" : path;

    [GeneratedRegex(@"^[-+]?[0-9]+$")]
    private static partial Regex DecimalInt();

    [GeneratedRegex(@"^0o[0-7]+$")]
    private static partial Regex OctalInt();

    [GeneratedRegex(@"^0x[0-9a-fA-F]+$")]
    private static partial Regex HexInt();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex Float();
}

public sealed class YamlToJsonException(string message) : Exception(message);

namespace NekoTrace.Web.Repositories.Traces;

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Creates the JSON elements that hold array and key-value list attributes.
/// </summary>
internal static partial class AttributeJson
{
    private static readonly JsonSerializerOptions sOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Converts the value to a JSON element whose text has readable characters instead of \u escapes.
    /// The text output shows that text, and attribute filters match against it.
    /// </summary>
    public static JsonElement ToElement<T>(T value) =>
        JsonElement.Parse(
            SurrogatePairOrOtherEscape().Replace(JsonSerializer.Serialize(value, sOptions), Unescape)
        );

    private static string Unescape(Match escape) =>
        escape.Groups["high"].Success
            ? string.Concat(ParseHex(escape.Groups["high"]), ParseHex(escape.Groups["low"]))
            : escape.Value;

    private static string ParseHex(Group hex) =>
        ((char)ushort.Parse(hex.ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();

    // JavaScriptEncoder always escapes characters such as emoji, as a surrogate pair.
    // The last alternative consumes every other escape,
    // so that the second backslash of an escaped backslash is not read as the start of a pair.
    [GeneratedRegex(
        @"\\(?:u(?<high>D[89AB][0-9A-F]{2})\\u(?<low>D[C-F][0-9A-F]{2})|.)",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant
    )]
    private static partial Regex SurrogatePairOrOtherEscape();
}

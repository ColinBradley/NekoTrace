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
            Escape().Replace(JsonSerializer.Serialize(value, sOptions), Unescape)
        );

    private static string Unescape(Match escape)
    {
        var codeUnits = escape.Groups["codeUnit"].Captures;

        return codeUnits.Count is 0
            ? escape.Value
            : string.Concat(
                codeUnits.Select(hex =>
                    (char)ushort.Parse(hex.ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                )
            );
    }

    // JavaScriptEncoder always escapes some characters outside ASCII, such as emoji and the ideographic space.
    // An emoji is escaped as a surrogate pair, and half a pair is not a character, so it stays escaped.
    // The last alternative consumes every other escape,
    // so that the second backslash of an escaped backslash is not read as the start of an escape.
    [GeneratedRegex(
        """
        \\(?:
            u(?<codeUnit>D[89AB][0-9A-F]{2})\\u(?<codeUnit>D[C-F][0-9A-F]{2})
            | u(?<codeUnit>(?!00[0-7]|D[89A-F])[0-9A-F]{4})
            | .
        )
        """,
        RegexOptions.ExplicitCapture | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant
    )]
    private static partial Regex Escape();
}

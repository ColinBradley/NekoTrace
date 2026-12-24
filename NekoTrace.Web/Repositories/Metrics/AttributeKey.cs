namespace NekoTrace.Web.Repositories.Metrics;

using NekoTrace.Web.Repositories.Traces;
using System.Text.Json;

/// <summary>
/// Creates the keys that tell sets of attributes apart.
/// </summary>
internal static class AttributeKey
{
    /// <summary>
    /// Creates a key that is equal for equal attributes, whatever their order.
    /// The type of a value counts, so the string "200" and the number 200 give different keys.
    /// Values that ingest stores alike give equal keys: an integer and a double with the same value,
    /// bytes and their base64 text, and a non-finite double and its name.
    /// The key stays the same after NekoTrace restarts.
    /// </summary>
    /// <param name="attributes">
    /// Attributes with distinct names, and values as <see cref="TracesRepository.ConvertAttributes"/> returns them.
    /// </param>
    public static string Create(IEnumerable<KeyValuePair<string, object?>> attributes) =>
        JsonSerializer.Serialize(SortByName(attributes));

    private static SortedDictionary<string, object?> SortByName(IEnumerable<KeyValuePair<string, object?>> attributes) =>
        new(
            attributes.ToDictionary(a => a.Key, a => SortNested(a.Value), StringComparer.Ordinal),
            StringComparer.Ordinal
        );

    /// <summary>Sorts the names in every key-value list that the value holds.</summary>
    private static object? SortNested(object? value) =>
        value switch
        {
            JsonElement { ValueKind: JsonValueKind.Object } list =>
                SortByName(list.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, (object?)p.Value))),
            JsonElement { ValueKind: JsonValueKind.Array } array =>
                array.EnumerateArray().Select(item => SortNested(item)),
            _ => value,
        };
}

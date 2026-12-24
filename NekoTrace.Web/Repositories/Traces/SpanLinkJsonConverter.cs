namespace NekoTrace.Web.Repositories.Traces;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Reads and writes the span links in trace files.
/// Files older than <see cref="TraceSerializableData.LINK_IDS_VERSION"/> store only a link's attributes, so their links are read with null ids.
/// </summary>
internal sealed class SpanLinkJsonConverter : JsonConverter<SpanLink>
{
    public override SpanLink Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var link = document.RootElement;

        // A converter can't see the file's version, so the format is worked out from the properties.
        // All three are checked, because an old link can have an attribute with any one of these names.
        if (link.TryGetProperty(nameof(SpanLink.TraceId), out var traceId)
            && link.TryGetProperty(nameof(SpanLink.SpanId), out var spanId)
            && link.TryGetProperty(nameof(SpanLink.Attributes), out var attributes)
            && attributes.ValueKind is JsonValueKind.Object
        )
        {
            return new SpanLink()
            {
                TraceId = traceId.GetString(),
                SpanId = spanId.GetString(),
                Attributes = ReadAttributes(attributes, options),
            };
        }

        return new SpanLink()
        {
            TraceId = null,
            SpanId = null,
            Attributes = ReadAttributes(link, options),
        };
    }

    public override void Write(
        Utf8JsonWriter writer,
        SpanLink value,
        JsonSerializerOptions options
    )
    {
        writer.WriteStartObject();
        writer.WriteString(nameof(SpanLink.TraceId), value.TraceId);
        writer.WriteString(nameof(SpanLink.SpanId), value.SpanId);
        writer.WritePropertyName(nameof(SpanLink.Attributes));
        JsonSerializer.Serialize(writer, value.Attributes, options);
        writer.WriteEndObject();
    }

    private static Dictionary<string, object?> ReadAttributes(
        JsonElement attributes,
        JsonSerializerOptions options
    ) =>
        attributes.Deserialize<Dictionary<string, object?>>(options) ?? [];
}

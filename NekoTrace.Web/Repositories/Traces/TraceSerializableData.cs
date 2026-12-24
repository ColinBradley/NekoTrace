namespace NekoTrace.Web.Repositories.Traces;

using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;

public sealed record TraceSerializableData
{
    /// <summary>
    /// How trace files are read and written. Every reader and writer of the format must use these — the
    /// attribute converter is what keeps a trace loaded from a file indistinguishable from the same trace
    /// received over OTLP.
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } =
        new(JsonSerializerDefaults.General)
        {
            // The default encoder writes characters such as é and & as \u escapes.
            // The escapes would show in the UI and stop filters from matching,
            // because both use the JSON text of array and key-value list attributes.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new AttributeValueJsonConverter(), new SpanLinkJsonConverter() },
        };

    // Written before the format carried a version. Base64 ids throughout, and old enough that some files
    // predate SpanData.TraceId existing at all, which makes them unreadable.
    public const int LEGACY_VERSION = 0;

    // Lowercase hex ids. Each link is an object of its attributes, without the ids of the span it links to.
    public const int HEX_IDS_VERSION = 1;

    // Each link is an object with the linked span's TraceId and SpanId, and the link's own Attributes.
    public const int LINK_IDS_VERSION = 2;

    public const int CURRENT_VERSION = LINK_IDS_VERSION;

    // Deliberately not `required`: legacy files have no version property and must still deserialise.
    // Whenever the shape changes, add a version and point CURRENT_VERSION at it,
    // so that an older build rejects the file instead of misreading it.
    public int Version { get; init; } = LEGACY_VERSION;

    public required string Id { get; init; }

    public required ImmutableArray<SpanData> Spans { get; init; }
}

namespace NekoTrace.Web.Repositories.Traces;

public sealed record SpanLink
{
    /// <summary>
    /// The id of the linked span's trace, as lowercase hex.
    /// Null when the exporter left the id out, or when the link was read from a trace file older than <see cref="TraceSerializableData.LINK_IDS_VERSION"/>.
    /// </summary>
    public required string? TraceId { get; init; }

    /// <summary>The id of the linked span, as lowercase hex. Null in the same cases as <see cref="TraceId"/>.</summary>
    public required string? SpanId { get; init; }

    public required Dictionary<string, object?> Attributes { get; init; }
}

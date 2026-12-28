namespace NekoTrace.Web.Repositories.Traces;

/// <summary>
/// The data sent to the trace viewer in one update.
/// <see cref="Spans"/> holds either every span of the trace or only the new ones.
/// </summary>
public sealed record TraceViewData
{
    public required string TraceId { get; init; }

    public required IEnumerable<SpanDataSlim> Spans { get; init; }

    public required Dictionary<string, double> MaxSpanDurationMsByName { get; init; }
}

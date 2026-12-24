namespace NekoTrace.Web.Repositories.Traces;

using System.Collections.Immutable;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;

public sealed record SpanDataSlim
{
    public required string Id { get; init; }

    public required string? ParentSpanId { get; init; }

    public required string Name { get; init; }

    public required SpanKind Kind { get; init; }

    public required Dictionary<string, object?> Attributes { get; init; }

    public required double StartTimeMs { get; init; }

    public required double EndTimeMs { get; init; }

    public required StatusCode StatusCode { get; init; }

    public required string? StatusMessage { get; init; }

    public required ImmutableArray<SpanEvent> Events { get; init; }

    public required ImmutableArray<SpanLink> Links { get; init; }
}

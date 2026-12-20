namespace NekoTrace.Web.Analysis.Results;

using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;

/// <summary>
/// A span in its place in the trace's tree.
/// Only <see cref="SpanTree"/> sets a node's properties, while it builds the tree.
/// Treat a node as immutable once you hold the <see cref="SpanTree"/>.
/// </summary>
internal sealed class SpanNode
{
    internal SpanNode(SpanData span)
    {
        this.Span = span;
    }

    public SpanData Span { get; }

    public SpanNode? Parent { get; internal set; }

    /// <summary>Chronological, earliest start first.</summary>
    public ImmutableArray<SpanNode> Children { get; internal set; } = [];

    /// <summary>Zero for a forest top.</summary>
    public int Depth { get; internal set; }

    /// <summary>
    /// The span's duration minus the union of its child intervals, not minus their sum.
    /// Children often overlap each other in an asynchronous trace,
    /// so subtracting the sum would take many spans below zero.
    /// </summary>
    public double SelfTimeMs { get; internal set; }

    /// <summary>
    /// True when the span named a parent that never arrived.
    /// An orphan is a forest top even though it has a parent id.
    /// Orphans are normal in a partially collected trace, and do not mean the data is corrupt.
    /// </summary>
    public bool IsOrphan { get; internal set; }

    public double DurationMs => this.Span.EndTimeMs - this.Span.StartTimeMs;

    public bool HasError =>
        this.Span.StatusCode is OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error;
}

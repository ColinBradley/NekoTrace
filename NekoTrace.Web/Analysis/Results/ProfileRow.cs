namespace NekoTrace.Web.Analysis.Results;

/// <summary>
/// One node of a <see cref="ProfileNode"/> tree with its path spelled out,
/// so that a profile can be passed as a list instead of as nested nodes.
/// </summary>
/// <remarks>
/// Profile rows are the JSON model of the profile endpoint, and the flat rendering walks the same rows.
/// A nested tree cannot be serialised safely,
/// because each node adds two JSON levels and System.Text.Json allows 32.
/// The depth of a profile is whatever was collected.
/// Raising the serialiser's limit turns the error into a stack overflow.
/// A caller can rebuild the tree from <see cref="Path"/> and <see cref="Depth"/>,
/// because the rows are in depth first order.
/// </remarks>
internal sealed record ProfileRow
{
    /// <summary>The names from the root down to this node, joined by <c>;</c>. Unique within a profile.</summary>
    public required string Path { get; init; }

    /// <summary>Zero for a root. Rows arrive depth first, so a parent always precedes its children.</summary>
    public required int Depth { get; init; }

    public required string Name { get; init; }

    public required int Count { get; init; }

    public required double TotalMs { get; init; }

    public required double SelfMs { get; init; }

    public required double MedianMs { get; init; }

    public required double P95Ms { get; init; }

    public required double MaxMs { get; init; }

    public required int ErrorCount { get; init; }

    /// <summary>
    /// The number of distinct child shapes among the merged spans.
    /// See <see cref="ProfileNode.DistinctChildShapes"/>.
    /// </summary>
    public required int DistinctChildShapes { get; init; }

    public required string SlowestSpanId { get; init; }
}

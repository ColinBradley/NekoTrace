namespace NekoTrace.Web.Analysis.Results;

/// <summary>
/// An entry in a rendered trace tree.
/// An entry is either one span (<see cref="TreeSpan"/>) or a merged group of spans (<see cref="TreeGroup"/>).
/// These are the only two kinds, so code that consumes a tree can switch on them.
/// </summary>
internal abstract record TreeNode
{
    /// <summary>Milliseconds from the start of the trace. Siblings in the tree are ordered by this offset.</summary>
    public required double OffsetMs { get; init; }
}

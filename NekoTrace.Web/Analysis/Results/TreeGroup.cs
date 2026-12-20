namespace NekoTrace.Web.Analysis.Results;

/// <summary>
/// Siblings that shared a name, merged into one entry.
/// </summary>
/// <remarks>
/// Never render a group in a way that could pass for a single span.
/// A group is often the finding, and a reader who takes it for one span will misread both the count and the timings.
/// </remarks>
internal sealed record TreeGroup : TreeNode
{
    /// <summary>The merged subtree, including the group's own totals and spread.</summary>
    public required ProfileNode Merged { get; init; }

    /// <summary>
    /// When the last member finished, in milliseconds from the start of the trace.
    /// Together with <see cref="TreeNode.OffsetMs"/>, it shows when the group was running.
    /// </summary>
    public required double EndOffsetMs { get; init; }
}

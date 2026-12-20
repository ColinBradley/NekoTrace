namespace NekoTrace.Web.Analysis.Results;

using System.Collections.Immutable;

/// <summary>One span, in its own right.</summary>
internal sealed record TreeSpan : TreeNode
{
    public required SpanNode Node { get; init; }

    public required ImmutableArray<TreeNode> Children { get; init; }

    /// <summary>
    /// The number of descendants left out because they are past the requested depth.
    /// Zero when none were left out.
    /// </summary>
    public required int UnrenderedDescendants { get; init; }
}

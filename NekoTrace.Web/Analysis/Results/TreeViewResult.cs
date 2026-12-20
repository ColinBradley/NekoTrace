namespace NekoTrace.Web.Analysis.Results;

using System.Collections.Immutable;

/// <summary>A rendered tree, with an account of everything left out of it.</summary>
/// <remarks>
/// Every count must be reported to the reader, along with the parameter that brings those spans back.
/// Otherwise the reader cannot tell why the output is shorter than the trace.
/// </remarks>
internal sealed record TreeViewResult
{
    public required ImmutableArray<TreeNode> Roots { get; init; }

    public required int HiddenSpanCount { get; init; }

    public required double HiddenDurationMs { get; init; }

    public required int CollapsedGroupCount { get; init; }

    public required int CollapsedSpanCount { get; init; }

    public required int UnrenderedByDepth { get; init; }

    /// <summary>Absolute milliseconds that every offset in the tree is measured from.</summary>
    public required double TraceStartMs { get; init; }
}

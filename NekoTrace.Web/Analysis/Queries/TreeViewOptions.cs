namespace NekoTrace.Web.Analysis.Queries;

using System.Collections.Immutable;

/// <summary>Options for <see cref="TreeView.Build"/>.</summary>
internal sealed record TreeViewOptions
{
    public static readonly TreeViewOptions Default = new();

    /// <summary>
    /// The number of siblings sharing a name at which they are merged into one group.
    /// Zero renders every span on its own line, which for a large trace is a very long output.
    /// </summary>
    public int CollapseThreshold { get; init; } = 3;

    /// <summary>
    /// Span names to drop, along with everything beneath them.
    /// The values match <c>HiddenSpanNames</c> in the trace viewer's query string,
    /// so that a URL copied from the UI means the same thing here.
    /// </summary>
    public ImmutableHashSet<string> HiddenSpanNames { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>
    /// Span ids to drop, along with everything beneath them.
    /// The values match <c>HiddenSpanIds</c> in the trace viewer's query string.
    /// </summary>
    public ImmutableHashSet<string> HiddenSpanIds { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>Names whose groups are listed member by member instead of being merged.</summary>
    public ImmutableHashSet<string> ExpandedNames { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>Levels below the starting point to render. Null renders all of them.</summary>
    public int? MaxDepth { get; init; }

    /// <summary>
    /// The id of the span to start from.
    /// Null starts at the trace's forest tops.
    /// An id that matches no span renders an empty tree.
    /// </summary>
    public string? RootSpanId { get; init; }
}

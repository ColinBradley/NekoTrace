namespace NekoTrace.Web.Analysis.Results;

using System.Collections.Immutable;

/// <summary>
/// The whole answer to a span search: how many spans matched, what all of them share, and the printed matches.
/// </summary>
/// <remarks>
/// This is the <c>format=json</c> model.
/// <see cref="Total"/> and <see cref="Common"/> describe every match, not only the printed ones.
/// <para>
/// <see cref="Common"/> repeats values that are also on the spans in <see cref="Matches"/>.
/// The text and flat renderings strip those values from each span, but this model keeps them,
/// so that each entry in <see cref="Matches"/> stays a complete span.
/// For example, <c>.common["url.path"]</c> gives the shared value,
/// and <c>.matches[].span.attributes</c> still holds every attribute.
/// </para>
/// </remarks>
internal sealed record SpanSearchResults
{
    /// <summary>The number of spans the query matched, not just the number in <see cref="Matches"/>.</summary>
    public required int Total { get; init; }

    /// <summary>
    /// The attributes that <em>every</em> match carries with the same value,
    /// computed over all <see cref="Total"/> matches.
    /// Empty when no attribute is shared by all of them.
    /// </summary>
    public required ImmutableSortedDictionary<string, object?> Common { get; init; }

    /// <summary>The first matches up to the limit, each with its whole span.</summary>
    public required ImmutableArray<SpanSearchResult> Matches { get; init; }
}

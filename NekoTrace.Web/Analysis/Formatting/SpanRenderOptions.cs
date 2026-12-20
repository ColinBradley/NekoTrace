namespace NekoTrace.Web.Analysis.Formatting;

/// <summary>How much of each span to render.</summary>
internal sealed record SpanRenderOptions
{
    public static readonly SpanRenderOptions Default = new();

    /// <summary>
    /// Whether to render the attributes that <see cref="AttributeSelector"/> keeps.
    /// When false, no attributes are rendered, whatever the selector would keep.
    /// </summary>
    public bool IncludeAttributes { get; init; } = true;

    /// <summary>
    /// Whether to render span events and their attributes.
    /// Off by default, because most spans have no events and an exception event's stack trace is long.
    /// </summary>
    public bool IncludeEvents { get; init; }

    /// <summary>
    /// Whether to shorten span ids with <see cref="SpanIdShortener"/>.
    /// Turn it off for whole ids, which a caller needs when it passes them to something other than this API.
    /// </summary>
    public bool ShortenSpanIds { get; init; } = true;
}

namespace NekoTrace.Web.Analysis.Formatting;

/// <summary>
/// Shortens the span ids in one response to the shortest prefix length that keeps them all unique.
/// Git shortens commit hashes in a similar way.
/// </summary>
/// <remarks>
/// Whole span ids take up a large share of a tree's output, and none of their characters carry meaning.
/// The single span endpoint and <c>startAtSpanId</c> accept a prefix, so a shortened id can still be passed back.
/// Every id in a response is cut to the same length rather than to its own minimum,
/// because a column of ids with one width is easier to read.
/// </remarks>
internal sealed class SpanIdShortener
{
    public const int MINIMUM_LENGTH = 4;

    private readonly int mLength;

    private SpanIdShortener(int length)
    {
        mLength = length;
    }

    /// <summary>Leaves every id whole. Used when <see cref="SpanRenderOptions.ShortenSpanIds"/> is off.</summary>
    public static SpanIdShortener None { get; } = new(int.MaxValue);

    public static SpanIdShortener For(IEnumerable<string> spanIds)
    {
        var ids = spanIds.Distinct(StringComparer.Ordinal).ToArray();

        if (ids.Length < 2)
        {
            return new SpanIdShortener(MINIMUM_LENGTH);
        }

        var longest = ids.Max(id => id.Length);

        for (var length = MINIMUM_LENGTH; length < longest; length++)
        {
            var prefixes = new HashSet<string>(StringComparer.Ordinal);
            var collided = false;

            foreach (var id in ids)
            {
                if (!prefixes.Add(id.Length <= length ? id : id[..length]))
                {
                    collided = true;

                    break;
                }
            }

            if (!collided)
            {
                return new SpanIdShortener(length);
            }
        }

        return new SpanIdShortener(longest);
    }

    public string Shorten(string spanId) =>
        spanId.Length <= mLength ? spanId : spanId[..mLength];
}

namespace NekoTrace.Web.Analysis.Queries;

using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;
using System.Globalization;

/// <summary>
/// A set of <c>key=value</c> attribute pairs matched against a span.
/// The syntax is <c>key=value;key=value</c>, the same as <c>TraceFilter.SpanAttributeFilter</c>.
/// A span matches when <em>any</em> pair matches.
/// Values are compared case insensitively, with numbers written as in the invariant culture.
/// </summary>
/// <remarks>
/// Keep the syntax in step with <c>TraceFilter.SpanAttributeFilter</c>,
/// so that a filter copied from the UI's address bar means the same thing to the analysis endpoints.
/// </remarks>
internal sealed record AttributeMatcher
{
    public static readonly AttributeMatcher Empty = new()
    {
        Pairs = ImmutableDictionary<string, string>.Empty,
    };

    public required ImmutableDictionary<string, string> Pairs { get; init; }

    public bool IsEmpty => this.Pairs.IsEmpty;

    public static AttributeMatcher Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Empty;
        }

        var pairs = value
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length is 2)
            .Select(parts => new KeyValuePair<string, string>(parts[0].Trim(), parts[1].Trim()))
            .Where(pair => !string.IsNullOrEmpty(pair.Key))
            .DistinctBy(pair => pair.Key, StringComparer.Ordinal);

        return new AttributeMatcher() { Pairs = pairs.ToImmutableDictionary(StringComparer.Ordinal) };
    }

    public bool Matches(SpanData span) =>
        !this.IsEmpty
        && this.Pairs.Any(pair =>
            span.Attributes.TryGetValue(pair.Key, out var value)
            && string.Equals(
                pair.Value,
                Convert.ToString(value, CultureInfo.InvariantCulture),
                StringComparison.OrdinalIgnoreCase
            )
        );
}

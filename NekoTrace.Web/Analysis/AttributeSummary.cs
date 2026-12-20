namespace NekoTrace.Web.Analysis;

using NekoTrace.Web.Analysis.Queries;
using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;

/// <summary>
/// Splits the attributes of a set of spans into the ones that every span shares and the ones that vary.
/// </summary>
/// <remarks>
/// Ingest copies the resource and scope attributes onto every span (see <c>TracesRepository.ConvertSpan</c>).
/// So keys such as <c>service.name</c>, <c>host.name</c> and <c>telemetry.sdk.*</c> repeat on every span.
/// Printing the shared keys once shortens the output and loses nothing.
/// Which keys are shared depends on the set.
/// For example, <c>service.name</c> is shared in a single-service trace but varies in a multi-service one.
/// </remarks>
internal sealed record AttributeSummary
{
    private static readonly AttributeSummary sEmpty = new()
    {
        Common = ImmutableSortedDictionary<string, object?>.Empty,
        SpanCount = 0,
    };

    /// <summary>Keys carried by every span in the set with the same value throughout, ordered by key.</summary>
    public required ImmutableSortedDictionary<string, object?> Common { get; init; }

    public required int SpanCount { get; init; }

    public static AttributeSummary Build(IReadOnlyCollection<SpanData> spans)
    {
        if (spans.Count is 0)
        {
            return sEmpty;
        }

        var candidates = new Dictionary<string, (object? Value, int Count, bool IsConstant)>(
            StringComparer.Ordinal
        );

        foreach (var span in spans)
        {
            foreach (var (key, value) in span.Attributes)
            {
                if (candidates.TryGetValue(key, out var candidate))
                {
                    candidates[key] = (
                        candidate.Value,
                        candidate.Count + 1,
                        candidate.IsConstant && RendersTheSame(candidate.Value, value)
                    );
                }
                else
                {
                    candidates[key] = (value, 1, true);
                }
            }
        }

        var common = ImmutableSortedDictionary.CreateBuilder<string, object?>(StringComparer.Ordinal);

        foreach (var (key, candidate) in candidates)
        {
            // A key is common only when every span in the set carries it.
            // A key that half the spans carry with one value is not common,
            // because hoisting it would claim that value for the other half too.
            if (candidate.IsConstant && candidate.Count == spans.Count)
            {
                common.Add(key, candidate.Value);
            }
        }

        return new AttributeSummary() { Common = common.ToImmutable(), SpanCount = spans.Count };
    }

    /// <summary>
    /// The attributes of <paramref name="span"/> that are not in <see cref="Common"/>, ordered by key.
    /// </summary>
    public IEnumerable<KeyValuePair<string, object?>> Varying(SpanData span) =>
        span.Attributes
            .Where(pair => !this.Common.ContainsKey(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal);

    /// <summary>
    /// Whether two attribute values count as the same value for hoisting.
    /// The values are compared by type and rendered text, not with <see cref="object.Equals(object?)"/>.
    /// A value read from a trace file can be a <see cref="System.Text.Json.JsonElement"/>
    /// (see <c>AttributeValueJsonConverter</c>), and <see cref="System.Text.Json.JsonElement"/> has no value equality.
    /// With <see cref="object.Equals(object?)"/>,
    /// two identical OTLP ArrayValues from the same file would never be hoisted.
    /// The type check keeps the long <c>1</c> apart from the string <c>"1"</c>,
    /// because the JSON format emits the hoisted value with its type.
    /// </summary>
    private static bool RendersTheSame(object? left, object? right) =>
        (left, right) switch
        {
            (null, null) => true,
            (null, _) or (_, null) => false,
            _ => left.GetType() == right.GetType()
                && string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal),
        };
}

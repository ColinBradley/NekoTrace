namespace NekoTrace.Web.Repositories.Metrics;

using System.Collections.Immutable;

public sealed record MetricHistogramPoint
{
    /// <summary>Identifies the point's series. Points of a metric with equal attributes have equal keys.</summary>
    public required string SeriesKey { get; init; }

    public required Dictionary<string, object?> Attributes { get; init; }

    public required DateTimeOffset StartTime { get; init; }

    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// The number of measurements in each bucket.
    /// There is one more bucket than there are <see cref="ExplicitBounds"/>.
    /// The last bucket counts everything above the last bound.
    /// </summary>
    public required ImmutableArray<ulong> BucketCounts { get; init; }

    /// <summary>The inclusive upper bound of each bucket except the last, in ascending order.</summary>
    public required ImmutableArray<double> ExplicitBounds { get; init; }
}

namespace NekoTrace.Web.Analysis.Results;

/// <summary>What every span sharing a name cost, wherever in the trace they were called from.</summary>
internal sealed record NameCost
{
    public required string Name { get; init; }

    public required DurationStatistics Durations { get; init; }

    /// <summary>
    /// The same statistics over self time instead of total duration.
    /// Outliers are judged on these, because a span that only <em>contains</em> a slow span is not slow itself.
    /// On total duration, the outermost instance of a name in a recursive trace would always look like a huge outlier.
    /// </summary>
    public required DurationStatistics SelfDurations { get; init; }

    public required double SelfMs { get; init; }

    /// <summary>
    /// <see cref="SelfMs"/> as a percentage of the trace's duration.
    /// Spans with this name that run in parallel can take it past 100%.
    /// </summary>
    public required double SelfPercent { get; init; }

    public required int ErrorCount { get; init; }

    public required string SlowestSpanId { get; init; }
}

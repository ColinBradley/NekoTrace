namespace NekoTrace.Web.Analysis.Queries;

/// <summary>
/// Options for <see cref="TraceSummary.Build"/>.
/// <see cref="Default"/> holds the values a caller gets without setting any.
/// </summary>
internal sealed record TraceSummaryOptions
{
    public static readonly TraceSummaryOptions Default = new();

    /// <summary>How many error spans are rendered in full, spread across the error classes.</summary>
    public int ErrorLimit { get; init; } = 10;

    /// <summary>How many entries each of the ranked lists carries.</summary>
    public int TopCount { get; init; } = 10;

    /// <summary>
    /// Spans that match any of these pairs are not counted as errors.
    /// The usual use is <c>http.response.status_code=404</c>, for the 404s that ASP.NET reports as failures.
    /// Nothing is excluded by default, because those 404s are noise in most traces but the point of a few.
    /// </summary>
    public AttributeMatcher ErrorExclusions { get; init; } = AttributeMatcher.Empty;

    /// <summary>
    /// The fewest spans a name needs before it can be reported as an outlier.
    /// With fewer spans, a slow tail is one slow span, not a pattern.
    /// </summary>
    public int OutlierMinimumSamples { get; init; } = 5;

    /// <summary>
    /// The lowest ratio of a name's slowest self time to its median self time at which the name counts as an outlier.
    /// </summary>
    public double OutlierTailRatio { get; init; } = 4;

    /// <summary>
    /// The shortest gap, in milliseconds, that is reported as dead time.
    /// Shorter gaps are scheduling jitter.
    /// </summary>
    public double MinimumGapMs { get; init; } = 10;
}

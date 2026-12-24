namespace NekoTrace.Web.Repositories.Metrics;

using System.Collections.Immutable;

public sealed class MetricHistograms : MetricItemBase
{
    private readonly Lock mLock = new();

    /// <summary>
    /// The points of each series, by <see cref="MetricHistogramPoint.SeriesKey"/> and then by start time.
    /// </summary>
    public ImmutableDictionary<string, ImmutableDictionary<DateTimeOffset, MetricHistogramPoint>> Histograms { get; private set; } =
        ImmutableDictionary.Create<string, ImmutableDictionary<DateTimeOffset, MetricHistogramPoint>>();

    internal void Add(IEnumerable<MetricHistogramPoint> histograms)
    {
        lock (mLock)
        {
            var histogramsBuilder = this.Histograms.ToBuilder();

            foreach (var newHistogram in histograms)
            {
                histogramsBuilder[newHistogram.SeriesKey] =
                    histogramsBuilder.TryGetValue(newHistogram.SeriesKey, out var histogramsByStartTime)
                        ? histogramsByStartTime.SetItem(newHistogram.StartTime, newHistogram)
                        : ImmutableDictionary.CreateRange([KeyValuePair.Create(newHistogram.StartTime, newHistogram)]);
            }

            this.Histograms = histogramsBuilder.ToImmutable();
        }

        this.RaiseUpdated();
    }
}
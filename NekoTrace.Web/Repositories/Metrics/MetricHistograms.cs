namespace NekoTrace.Web.Repositories.Metrics;

using System.Collections.Immutable;

public sealed class MetricHistograms : MetricItemBase
{
    private readonly Lock mLock = new();

    public ImmutableDictionary<string, ImmutableDictionary<DateTimeOffset, MetricHistogramPoint>> Histograms { get; private set; } =
        ImmutableDictionary.Create<string, ImmutableDictionary<DateTimeOffset, MetricHistogramPoint>>();

    internal void Add(IEnumerable<MetricHistogramPoint> histograms)
    {
        lock (mLock)
        {
            var histogramsBuilder = this.Histograms.ToBuilder();

            foreach (var newHistogram in histograms)
            {
                var key = string.Join(
                    ';',
                    newHistogram.Attributes
                        .OrderBy(a => a.Key, StringComparer.Ordinal)
                        .Select(a => $"{a.Key}:{a.Value as string}")
                );

                histogramsBuilder[key] =
                    this.Histograms.TryGetValue(key, out var histogramsByStartTime)
                        ? histogramsByStartTime.SetItem(newHistogram.StartTime, newHistogram)
                        : ImmutableDictionary.CreateRange([KeyValuePair.Create(newHistogram.StartTime, newHistogram)]);
            }

            this.Histograms = histogramsBuilder.ToImmutable();
        }

        this.RaiseUpdated();
    }
}
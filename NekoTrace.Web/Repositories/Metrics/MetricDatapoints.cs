namespace NekoTrace.Web.Repositories.Metrics;

using System.Collections.Immutable;

public sealed class MetricDatapoints : MetricItemBase
{
    private readonly Lock mLock = new();

    // Every point of a series shares one key string, because a copy per point would take a lot of memory.
    private readonly HashSet<string> mSeriesKeys = new(StringComparer.Ordinal);

    public ImmutableList<MetricNumberPoint> DataPoints { get; private set; } = [];

    internal void Add(IEnumerable<MetricNumberPoint> dataPoints)
    {
        lock (mLock)
        {
            this.DataPoints = this.DataPoints.AddRange(dataPoints.Select(this.ShareSeriesKey));
        }

        this.RaiseUpdated();
    }

    internal void Remove(Predicate<MetricNumberPoint> predicate)
    {
        bool hasUpdated;
        lock (mLock)
        {
            var originalCount = this.DataPoints.Count;

            this.DataPoints = this.DataPoints.RemoveAll(predicate);

            hasUpdated = originalCount != this.DataPoints.Count;

            if (hasUpdated)
            {
                mSeriesKeys.IntersectWith(this.DataPoints.Select(p => p.SeriesKey));
            }
        }

        if (hasUpdated)
        {
            this.RaiseUpdated();
        }
    }

    private MetricNumberPoint ShareSeriesKey(MetricNumberPoint point)
    {
        if (mSeriesKeys.TryGetValue(point.SeriesKey, out var sharedKey))
        {
            return point with { SeriesKey = sharedKey };
        }

        mSeriesKeys.Add(point.SeriesKey);

        return point;
    }
}

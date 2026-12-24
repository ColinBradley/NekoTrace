namespace NekoTrace.Web.Repositories.Metrics;

using System.Collections.Immutable;

public sealed class MetricDatapoints : MetricItemBase
{
    private readonly Lock mLock = new();

    public ImmutableList<MetricNumberPoint> DataPoints { get; private set; } = [];

    internal void Add(IEnumerable<MetricNumberPoint> dataPoints)
    {
        lock (mLock)
        {
            this.DataPoints = this.DataPoints.AddRange(dataPoints);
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
        }

        if (hasUpdated)
        {
            this.RaiseUpdated();
        }
    }
}
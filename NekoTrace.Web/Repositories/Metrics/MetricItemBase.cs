namespace NekoTrace.Web.Repositories.Metrics;

public abstract class MetricItemBase
{
    public event Action? Updated;

    /// <summary>
    /// Identifies the metric in a URL.
    /// The same metric gets the same ID after NekoTrace restarts, so links to it keep working.
    /// </summary>
    public required string Id { get; init; }

    public required MetricResource Resource { get; init; }

    public required string ScopeName { get; init; }

    public required string Name { get; init; }

    public required string Description { get; init; }

    protected void RaiseUpdated()
    {
        this.Updated?.Invoke();
    }
}
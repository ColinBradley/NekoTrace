namespace NekoTrace.Web.Repositories.Metrics;

public sealed class MetricResource
{
    /// <summary>Identifies the resource. Resources with equal attributes have equal keys.</summary>
    public required string Key { get; init; }

    public required IReadOnlyDictionary<string, object?> Attributes { get; init; }
}

namespace NekoTrace.Web.Repositories.Metrics;

/// <summary>One measurement of a sum or a gauge.</summary>
public sealed record MetricNumberPoint
{
    public required Dictionary<string, object?> Attributes { get; init; }

    public required DateTimeOffset StartTime { get; init; }

    public required DateTimeOffset Time { get; init; }

    /// <summary>Null when the exporter recorded no value for this time.</summary>
    public required double? Value { get; init; }
}

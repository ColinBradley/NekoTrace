namespace NekoTrace.Web.Repositories.Metrics;

using Microsoft.Extensions.Configuration;
using NekoTrace.Web.Configuration;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Utilities;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using System;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class MetricsRepository : IDisposable
{
    private readonly IConfiguration mConfiguration;

    private readonly BetterReaderWriterLock mResourcesLock = new();
    private readonly BetterReaderWriterLock mSumsLock = new();
    private readonly BetterReaderWriterLock mGaugesLock = new();
    private readonly BetterReaderWriterLock mHistogramsLock = new();

    private readonly Timer mTrimTimer;

    public event Action? Updated;

    public MetricsRepository(IConfiguration configuration)
    {
        mConfiguration = configuration;
        mTrimTimer = new Timer(this.mTrimTimer_Tick, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public ImmutableList<MetricResource> Resources { get; private set; } = [];

    public ImmutableList<MetricDatapoints> Sums { get; private set; } = [];

    public ImmutableList<MetricDatapoints> Gauges { get; private set; } = [];

    public ImmutableList<MetricHistograms> Histograms { get; private set; } = [];

    internal MetricResource GetResource(IReadOnlyDictionary<string, object?> attributes)
    {
        var key = AttributeKey.Create(attributes);

        return mResourcesLock.GetOrCreate(
            () =>
                this.Resources.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.Ordinal)),
            () =>
            {
                var resource = new MetricResource()
                {
                    Key = key,
                    Attributes = attributes,
                };

                this.Resources = this.Resources.Add(resource);

                this.Updated?.Invoke();

                return resource;
            }
        );
    }

    internal MetricDatapoints GetSum(MetricResource resource, string scopeName, string metricName, string metricDescription)
    {
        return mSumsLock.GetOrCreate(
            () =>
                this.Sums.FirstOrDefault(s =>
                    object.ReferenceEquals(s.Resource, resource)
                    && string.Equals(s.ScopeName, scopeName, StringComparison.Ordinal)
                    && string.Equals(s.Name, metricName, StringComparison.Ordinal)
                ),
            () =>
            {
                var sum = new MetricDatapoints()
                {
                    Id = CreateId("sum", resource, scopeName, metricName),
                    Resource = resource,
                    ScopeName = scopeName,
                    Name = metricName,
                    Description = metricDescription,
                };

                this.Sums = this.Sums.Add(sum);

                this.Updated?.Invoke();

                return sum;
            }
        );
    }

    internal MetricDatapoints GetGauge(MetricResource resource, string scopeName, string metricName, string metricDescription)
    {
        return mGaugesLock.GetOrCreate(
            () =>
                this.Gauges.FirstOrDefault(s =>
                    object.ReferenceEquals(s.Resource, resource)
                    && string.Equals(s.ScopeName, scopeName, StringComparison.Ordinal)
                    && string.Equals(s.Name, metricName, StringComparison.Ordinal)
                ),
            () =>
            {
                var gauge = new MetricDatapoints()
                {
                    Id = CreateId("gauge", resource, scopeName, metricName),
                    Resource = resource,
                    ScopeName = scopeName,
                    Name = metricName,
                    Description = metricDescription,
                };

                this.Gauges = this.Gauges.Add(gauge);

                this.Updated?.Invoke();

                return gauge;
            }
        );
    }

    internal MetricHistograms GetHistograms(MetricResource resource, string scopeName, string metricName, string metricDescription)
    {
        return mHistogramsLock.GetOrCreate(
            () =>
                this.Histograms.FirstOrDefault(s =>
                    object.ReferenceEquals(s.Resource, resource)
                    && string.Equals(s.ScopeName, scopeName, StringComparison.Ordinal)
                    && string.Equals(s.Name, metricName, StringComparison.Ordinal)
                ),
            () =>
            {
                var histograms = new MetricHistograms()
                {
                    Id = CreateId("histogram", resource, scopeName, metricName),
                    Resource = resource,
                    ScopeName = scopeName,
                    Name = metricName,
                    Description = metricDescription,
                };

                this.Histograms = this.Histograms.Add(histograms);

                this.Updated?.Invoke();

                return histograms;
            }
        );
    }

    internal ExportMetricsServiceResponse ProcessMetrics(ExportMetricsServiceRequest request)
    {
        foreach (var resourceMetric in request.ResourceMetrics)
        {
            var resource = this.GetResource(
                TracesRepository.ToDictionarySafe(
                    TracesRepository.ConvertAttributes((resourceMetric.Resource ?? new Resource()).Attributes)
                        .Where(a => !a.Key.StartsWith("telemetry.sdk.", StringComparison.OrdinalIgnoreCase))
                )
            );

            foreach (var scopeMetrics in resourceMetric.ScopeMetrics)
            {
                // OTLP defines an unset scope as equivalent to a scope with an empty name.
                var scopeName = scopeMetrics.Scope?.Name ?? string.Empty;

                foreach (var metric in scopeMetrics.Metrics)
                {
                    switch (metric.DataCase)
                    {
                        case Metric.DataOneofCase.None:
                            continue;
                        case Metric.DataOneofCase.Gauge:
                            var gauge = this.GetGauge(resource, scopeName, metric.Name, metric.Description);
                            gauge.Add(metric.Gauge.DataPoints.Select(ConvertPoint));
                            break;
                        case Metric.DataOneofCase.Sum:
                            var sum = this.GetSum(resource, scopeName, metric.Name, metric.Description);
                            sum.Add(metric.Sum.DataPoints.Select(ConvertPoint));
                            break;
                        case Metric.DataOneofCase.Histogram:
                            var histograms = this.GetHistograms(resource, scopeName, metric.Name, metric.Description);
                            histograms.Add(metric.Histogram.DataPoints.Select(ConvertPoint));
                            break;
                        case Metric.DataOneofCase.ExponentialHistogram:
                            break;
                        case Metric.DataOneofCase.Summary:
                            break;
                    }
                }
            }
        }

        return new ExportMetricsServiceResponse()
        {
            PartialSuccess = new ExportMetricsPartialSuccess()
            {
                RejectedDataPoints = 0,
                ErrorMessage = string.Empty,
            },
        };
    }

    private void mTrimTimer_Tick(object? _)
    {
        var nekoTraceConfig = NekoTraceConfiguration.Get(mConfiguration);

        var maxMetricAge = nekoTraceConfig.MaxMetricAge;
        if (maxMetricAge is null)
        {
            return;
        }

        var oldestTime = DateTimeOffset.UtcNow.Subtract(maxMetricAge.Value);

        using (mSumsLock.Write())
        {
            foreach (var sum in this.Sums)
            {
                sum.Remove(p => p.Time < oldestTime);
            }
        }

        using (mGaugesLock.Write())
        {
            foreach (var gauge in this.Gauges)
            {
                gauge.Remove(p => p.Time < oldestTime);
            }
        }
    }

    public void Dispose()
    {
        mTrimTimer.Dispose();
        mResourcesLock.Dispose();
        mSumsLock.Dispose();
        mGaugesLock.Dispose();
        mHistogramsLock.Dispose();
    }

    private static string CreateId(string kind, MetricResource resource, string scopeName, string metricName)
    {
        // The JSON array keeps the parts apart. Joined as plain text, "ab" and "c" would give the same ID as "a" and "bc".
        var identity = JsonSerializer.SerializeToUtf8Bytes<string[]>(
            [kind, scopeName, metricName, resource.Key]
        );

        return Convert.ToHexStringLower(SHA256.HashData(identity).AsSpan(0, 16));
    }

    private static MetricNumberPoint ConvertPoint(NumberDataPoint point)
    {
        var attributes = TracesRepository.ToDictionarySafe(TracesRepository.ConvertAttributes(point.Attributes));

        return new()
        {
            SeriesKey = AttributeKey.Create(attributes),
            Attributes = attributes,
            StartTime = TracesRepository.TimeFromUnixNano(point.StartTimeUnixNano),
            Time = TracesRepository.TimeFromUnixNano(point.TimeUnixNano),
            Value = point.ValueCase switch
            {
                NumberDataPoint.ValueOneofCase.AsInt => point.AsInt,
                NumberDataPoint.ValueOneofCase.AsDouble => point.AsDouble,
                _ => null,
            },
        };
    }

    private static MetricHistogramPoint ConvertPoint(HistogramDataPoint point)
    {
        var attributes = TracesRepository.ToDictionarySafe(TracesRepository.ConvertAttributes(point.Attributes));

        return new()
        {
            SeriesKey = AttributeKey.Create(attributes),
            Attributes = attributes,
            StartTime = TracesRepository.TimeFromUnixNano(point.StartTimeUnixNano),
            Time = TracesRepository.TimeFromUnixNano(point.TimeUnixNano),
            BucketCounts = [.. point.BucketCounts],
            ExplicitBounds = [.. point.ExplicitBounds],
        };
    }
}
namespace NekoTrace.Tests.Repositories;

using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Metrics;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using Xunit;

public sealed class MetricsRepositoryTests
{
    private static readonly KeyValue[] sResource =
        [Otlp.Attribute("service.name", "checkout"), Otlp.Attribute("service.instance.id", "1")];

    [Fact]
    public void ProcessMetrics_GivesEachMetricItsOwnId()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var gauge = new Metric() { Name = "requests", Gauge = new Gauge() };

        repository.ProcessMetrics(Request(gauge, "scope", sResource));
        repository.ProcessMetrics(Request(gauge, "other.scope", sResource));
        repository.ProcessMetrics(Request(gauge, "scope", [Otlp.Attribute("service.name", "basket")]));
        repository.ProcessMetrics(Request(new Metric() { Name = "errors", Gauge = new Gauge() }, "scope", sResource));
        repository.ProcessMetrics(Request(new Metric() { Name = "requests", Sum = new Sum() }, "scope", sResource));
        repository.ProcessMetrics(Request(new Metric() { Name = "requests", Histogram = new Histogram() }, "scope", sResource));

        string[] ids =
        [
            .. repository.Gauges.Select(m => m.Id),
            .. repository.Sums.Select(m => m.Id),
            .. repository.Histograms.Select(m => m.Id),
        ];

        Assert.Equal(6, ids.Length);
        Assert.Distinct(ids);
    }

    [Fact]
    public void ProcessMetrics_GivesTheSameMetricTheSameIdInEveryRepository()
    {
        var gauge = new Metric() { Name = "requests", Gauge = new Gauge() };

        using var repository = new MetricsRepository(Fake.Configuration());
        using var otherRepository = new MetricsRepository(Fake.Configuration());

        repository.ProcessMetrics(Request(gauge, "scope", sResource));
        otherRepository.ProcessMetrics(Request(gauge, "scope", [.. sResource.Reverse()]));

        Assert.Equal(Assert.Single(repository.Gauges).Id, Assert.Single(otherRepository.Gauges).Id);
    }

    [Fact]
    public void ProcessMetrics_ConvertsNumberPoints()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "requests", Gauge = new Gauge() };
        metric.Gauge.DataPoints.Add(
            new NumberDataPoint()
            {
                StartTimeUnixNano = 1_000_000_000,
                TimeUnixNano = 2_000_000_000,
                AsInt = 3,
                Attributes = { Otlp.Attribute("route", "/things"), Otlp.Attribute("status", 200) },
            }
        );
        metric.Gauge.DataPoints.Add(new NumberDataPoint() { AsDouble = 1.5 });
        metric.Gauge.DataPoints.Add(new NumberDataPoint());

        repository.ProcessMetrics(Request(metric, "scope", sResource));

        var points = Assert.Single(repository.Gauges).DataPoints;

        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(1), points[0].StartTime);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(2), points[0].Time);
        Assert.Equal("/things", points[0].Attributes["route"]);
        Assert.Equal(200L, points[0].Attributes["status"]);
        Assert.Equal([3, 1.5, null], points.Select(p => p.Value));
    }

    [Fact]
    public void ProcessMetrics_ConvertsHistogramPoints()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "duration", Histogram = new Histogram() };
        metric.Histogram.DataPoints.Add(
            new HistogramDataPoint()
            {
                StartTimeUnixNano = 1_000_000_000,
                TimeUnixNano = 2_000_000_000,
                BucketCounts = { 1, 2, 3 },
                ExplicitBounds = { 0.5, 1 },
                Attributes = { Otlp.Attribute("route", "/things") },
            }
        );

        repository.ProcessMetrics(Request(metric, "scope", sResource));

        var (key, points) = Assert.Single(Assert.Single(repository.Histograms).Histograms);
        var point = Assert.Single(points).Value;

        Assert.Equal("route:/things", key);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(1), point.StartTime);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(2), point.Time);
        Assert.Equal("/things", point.Attributes["route"]);
        Assert.Equal([1ul, 2ul, 3ul], point.BucketCounts);
        Assert.Equal([0.5, 1], point.ExplicitBounds);
    }

    private static ExportMetricsServiceRequest Request(Metric metric, string scopeName, KeyValue[] resourceAttributes) =>
        new()
        {
            ResourceMetrics =
            {
                new ResourceMetrics()
                {
                    Resource = new Resource() { Attributes = { resourceAttributes } },
                    ScopeMetrics =
                    {
                        new ScopeMetrics()
                        {
                            Scope = new InstrumentationScope() { Name = scopeName },
                            Metrics = { metric },
                        },
                    },
                },
            },
        };
}

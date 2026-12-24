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

    /// <summary>Attributes that differ only in the value or the presence of one attribute, in OTLP/JSON.</summary>
    private static readonly KeyValue[][] sDifferentAttributes =
    [
        [],
        .. new[]
        {
            """{}""",
            """{"stringValue":""}""",
            """{"stringValue":"200"}""",
            """{"stringValue":"true"}""",
            """{"intValue":"200"}""",
            """{"intValue":"500"}""",
            """{"boolValue":true}""",
            """{"boolValue":false}""",
            """{"doubleValue":0.5}""",
            """{"doubleValue":"NaN"}""",
            """{"bytesValue":"aGk="}""",
            """{"arrayValue":{}}""",
            """{"arrayValue":{"values":[{"stringValue":"x"},{"stringValue":"y"}]}}""",
            """{"arrayValue":{"values":[{"stringValue":"y"},{"stringValue":"x"}]}}""",
            """{"kvlistValue":{}}""",
            """{"kvlistValue":{"values":[{"key":"a","value":{"intValue":"1"}}]}}""",
            """{"kvlistValue":{"values":[{"key":"a","value":{"intValue":"2"}}]}}""",
        }.Select(json => new[] { new KeyValue() { Key = "sample.key", Value = AnyValue.Parser.ParseJson(json) } }),
    ];

    [Fact]
    public void DifferentAttributes_HasEveryOtlpType()
    {
        var covered = sDifferentAttributes.SelectMany(attributes => attributes).Select(a => a.Value.ValueCase);

        Assert.Equal(Enum.GetValues<AnyValue.ValueOneofCase>().Order(), covered.Distinct().Order());
    }

    [Fact]
    public void ProcessMetrics_KeepsHistogramsWithDifferentAttributes()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "duration", Histogram = new Histogram() };
        metric.Histogram.DataPoints.AddRange(
            sDifferentAttributes.Select(
                (attributes, index) =>
                    new HistogramDataPoint() { BucketCounts = { (ulong)index }, Attributes = { attributes } }
            )
        );

        repository.ProcessMetrics(Request(metric, "scope", sResource));

        var counts = Assert.Single(repository.Histograms).Histograms.Values
            .Select(points => Assert.Single(Assert.Single(points).Value.BucketCounts));

        Assert.Equal(Enumerable.Range(0, sDifferentAttributes.Length).Select(i => (ulong)i), counts.Order());
    }

    [Fact]
    public void ProcessMetrics_GivesNumberPointsWithDifferentAttributesTheirOwnSeries()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "requests", Sum = new Sum() };
        metric.Sum.DataPoints.AddRange(
            sDifferentAttributes.Select(attributes => new NumberDataPoint() { Attributes = { attributes } })
        );

        repository.ProcessMetrics(Request(metric, "scope", sResource));

        var points = Assert.Single(repository.Sums).DataPoints;

        Assert.Equal(sDifferentAttributes.Length, points.Count);
        Assert.Distinct(points.Select(p => p.SeriesKey));
    }

    [Fact]
    public void ProcessMetrics_SharesOneSeriesKeyBetweenTheNumberPointsOfASeries()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "requests", Sum = new Sum() };
        metric.Sum.DataPoints.Add(new NumberDataPoint() { Attributes = { Otlp.Attribute("status", 200) } });

        repository.ProcessMetrics(Request(metric, "scope", sResource));
        repository.ProcessMetrics(Request(metric, "scope", sResource));

        var points = Assert.Single(repository.Sums).DataPoints;

        Assert.Equal(2, points.Count);
        Assert.Same(points[0].SeriesKey, points[1].SeriesKey);
    }

    [Fact]
    public void ProcessMetrics_KeepsMetricsOfDifferentResourcesApart()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var gauge = new Metric() { Name = "requests", Gauge = new Gauge() };

        foreach (var attributes in sDifferentAttributes)
        {
            repository.ProcessMetrics(Request(gauge, "scope", [.. sResource, .. attributes]));
        }

        Assert.Equal(sDifferentAttributes.Length, repository.Resources.Count);
        Assert.Equal(sDifferentAttributes.Length, repository.Gauges.Count);
        Assert.Distinct(repository.Gauges.Select(m => m.Id));
    }

    [Fact]
    public void ProcessMetrics_IgnoresTheOrderOfAttributes()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        KeyValue[] nested = [Otlp.Attribute("a", 1), Otlp.Attribute("b", "x")];
        KeyValue[] attributes = [Otlp.Attribute("status", 200), List("list", nested), ListInArray("array", nested)];
        KeyValue[] reversed =
            [ListInArray("array", [.. nested.Reverse()]), List("list", [.. nested.Reverse()]), Otlp.Attribute("status", 200)];

        foreach (var ordered in new[] { attributes, reversed })
        {
            var sum = new Metric() { Name = "requests", Sum = new Sum() };
            sum.Sum.DataPoints.Add(new NumberDataPoint() { Attributes = { ordered } });

            var histogram = new Metric() { Name = "duration", Histogram = new Histogram() };
            histogram.Histogram.DataPoints.Add(new HistogramDataPoint() { Attributes = { ordered } });

            repository.ProcessMetrics(Request(sum, "scope", ordered));
            repository.ProcessMetrics(Request(histogram, "scope", ordered));
        }

        Assert.Single(repository.Resources);
        Assert.Single(Assert.Single(repository.Sums).DataPoints.Select(p => p.SeriesKey).Distinct());
        Assert.Single(Assert.Single(repository.Histograms).Histograms);
    }

    [Fact]
    public void ProcessMetrics_KeepsEveryStartTimeOfAHistogramInOneRequest()
    {
        using var repository = new MetricsRepository(Fake.Configuration());

        var metric = new Metric() { Name = "duration", Histogram = new Histogram() };
        metric.Histogram.DataPoints.Add(new HistogramDataPoint() { StartTimeUnixNano = 1_000_000_000 });
        metric.Histogram.DataPoints.Add(new HistogramDataPoint() { StartTimeUnixNano = 2_000_000_000 });

        repository.ProcessMetrics(Request(metric, "scope", sResource));

        Assert.Equal(2, Assert.Single(Assert.Single(repository.Histograms).Histograms).Value.Count);
    }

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

        Assert.Equal(point.SeriesKey, key);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(1), point.StartTime);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(2), point.Time);
        Assert.Equal("/things", point.Attributes["route"]);
        Assert.Equal([1ul, 2ul, 3ul], point.BucketCounts);
        Assert.Equal([0.5, 1], point.ExplicitBounds);
    }

    private static KeyValue List(string key, KeyValue[] items) =>
        new() { Key = key, Value = ListValue(items) };

    private static KeyValue ListInArray(string key, KeyValue[] items) =>
        new() { Key = key, Value = new AnyValue() { ArrayValue = new ArrayValue() { Values = { ListValue(items) } } } };

    private static AnyValue ListValue(KeyValue[] items) =>
        new() { KvlistValue = new KeyValueList() { Values = { items } } };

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

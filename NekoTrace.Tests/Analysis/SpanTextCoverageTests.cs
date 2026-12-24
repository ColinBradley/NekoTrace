namespace NekoTrace.Tests.Analysis;

using NekoTrace.Tests.TestData;
using NekoTrace.Web.Analysis;
using NekoTrace.Web.Mcp;
using NekoTrace.Web.Repositories.Traces;
using Xunit;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;

/// <summary>
/// Checks that the <c>get_span</c> text shows every stored property of a span, except the ones listed here.
/// </summary>
public sealed class SpanTextCoverageTests
{
    private const string TRACE_ID = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string SPAN_ID = "bbbbbbbbbbbbbbbb";
    private const string PARENT_SPAN_ID = "cccccccccccccccc";
    private const string LINK_TRACE_ID = "dddddddddddddddddddddddddddddddd";
    private const string LINK_SPAN_ID = "eeeeeeeeeeeeeeee";

    /// <summary>The properties that the text leaves out.</summary>
    private static readonly HashSet<string> sNotShown = new(StringComparer.Ordinal)
    {
        // The caller has to give the trace id to get the span.
        "SpanData.TraceId",
        // These repeat StartTime and EndTime.
        "SpanData.StartTimeMs",
        "SpanData.EndTimeMs",
        "SpanData.TraceState",
    };

    /// <summary>The text that shows each property of <see cref="sSpan"/>.</summary>
    private static readonly Dictionary<string, string> sShownAs = new(StringComparer.Ordinal)
    {
        ["SpanData.Id"] = SPAN_ID,
        ["SpanData.ParentSpanId"] = PARENT_SPAN_ID,
        ["SpanData.Name"] = "sample span",
        ["SpanData.Kind"] = "kind=Producer",
        ["SpanData.Attributes"] = "span.key=span value",
        ["SpanData.StartTime"] = "2026-01-02T03:04:05.678Z",
        // The end time is shown as the duration.
        ["SpanData.EndTime"] = "1.23s",
        ["SpanData.StatusCode"] = "status=Error",
        ["SpanData.StatusMessage"] = "sample status message",
        ["SpanData.Events"] = "event sample event",
        ["SpanData.Links"] = "link trace=",
        ["SpanEvent.Name"] = "sample event",
        ["SpanEvent.Time"] = "2026-01-02T03:04:06.789Z",
        ["SpanEvent.Attributes"] = "event.key=event value",
        ["SpanLink.TraceId"] = LINK_TRACE_ID,
        ["SpanLink.SpanId"] = LINK_SPAN_ID,
        ["SpanLink.Attributes"] = "link.key=link value",
    };

    private static readonly DateTimeOffset sStart = new(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero);

    private static readonly SpanData sSpan = new()
    {
        Id = SPAN_ID,
        TraceId = TRACE_ID,
        ParentSpanId = PARENT_SPAN_ID,
        Name = "sample span",
        Kind = SpanKind.Producer,
        Attributes = new() { ["span.key"] = "span value" },
        StartTime = sStart,
        StartTimeMs = sStart.ToUnixTimeMilliseconds(),
        EndTime = sStart.AddMilliseconds(1230),
        EndTimeMs = sStart.ToUnixTimeMilliseconds() + 1230,
        StatusCode = StatusCode.Error,
        StatusMessage = "sample status message",
        TraceState = "sample=state",
        Events =
        [
            new SpanEvent()
            {
                Name = "sample event",
                Time = sStart.AddMilliseconds(1111),
                Attributes = new() { ["event.key"] = "event value" },
            },
        ],
        Links =
        [
            new SpanLink()
            {
                TraceId = LINK_TRACE_ID,
                SpanId = LINK_SPAN_ID,
                Attributes = new() { ["link.key"] = "link value" },
            },
        ],
    };

    /// <summary>
    /// Every property that the text should show.
    /// Properties with no setter are left out, because they are computed from the others.
    /// </summary>
    public static TheoryData<string> PropertyNames =>
    [
        .. new[] { typeof(SpanData), typeof(SpanEvent), typeof(SpanLink) }
            .SelectMany(type => type.GetProperties())
            .Where(property => property.CanWrite)
            .Select(property => $"{property.DeclaringType?.Name}.{property.Name}")
            .Where(name => !sNotShown.Contains(name)),
    ];

    [Theory]
    [MemberData(nameof(PropertyNames))]
    public void GetSpan_ShowsEveryPropertyNotListedAsNotShown(string propertyName)
    {
        Assert.True(
            sShownAs.TryGetValue(propertyName, out var expected),
            $"Show {propertyName} in the get_span text and add it to {nameof(sShownAs)}, or add it to {nameof(sNotShown)}."
        );

        using var traces = Fake.TracesRepository();
        traces.GetOrAddTrace(TRACE_ID).AddSpan(sSpan);

        var text = new TraceTools(new TraceViews(traces)).GetSpan(SPAN_ID, TRACE_ID);

        Assert.Contains(expected, text, StringComparison.Ordinal);
    }
}

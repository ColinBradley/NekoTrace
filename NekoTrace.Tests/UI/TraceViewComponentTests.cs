namespace NekoTrace.Tests.UI;

using Bunit;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.UI.Components;
using Xunit;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;
using OtlpSpan = OpenTelemetry.Proto.Trace.V1.Span;

/// <summary>
/// Checks what the component sends to the trace viewer in the browser.
/// </summary>
public sealed class TraceViewComponentTests : TelemetryUITestBase
{
    private const string EARLIEST_SPAN_ID = "1111111111111111";

    private static readonly TimeSpan sRefreshInterval =
        TimeSpan.FromMilliseconds(LiveComponentBase.REFRESH_INTERVAL_MS);

    private static readonly HashSet<string> sNotSentSpanDataProperties = new(StringComparer.Ordinal)
    {
        // TraceViewData has the trace id once for all of its spans.
        nameof(SpanData.TraceId),
        // The viewer uses StartTimeMs and EndTimeMs instead of these.
        nameof(SpanData.StartTime),
        nameof(SpanData.EndTime),
        nameof(SpanData.Duration),
        nameof(SpanData.DurationText),
        // The viewer doesn't show the trace state.
        nameof(SpanData.TraceState),
    };

    public static TheoryData<string> SpanDataPropertyNames =>
        [.. typeof(SpanData).GetProperties().Select(property => property.Name)];

    private IReadOnlyList<JSRuntimeInvocation> FullSends => this.ViewerModule.Invocations["initialize"];

    private IReadOnlyList<JSRuntimeInvocation> NewSpanSends => this.ViewerModule.Invocations["addSpans"];

    [Theory]
    [MemberData(nameof(SpanDataPropertyNames))]
    public void Render_SendsTheSpanPropertyUnlessItIsListedAsNotSent(string propertyName)
    {
        var sentProperty = typeof(SpanDataSlim).GetProperty(propertyName);

        if (sNotSentSpanDataProperties.Contains(propertyName))
        {
            Assert.True(
                sentProperty is null,
                $"{propertyName} is sent, so remove it from {nameof(sNotSentSpanDataProperties)}."
            );
            return;
        }

        Assert.True(
            sentProperty is not null,
            $"{propertyName} isn't sent. Add it to {nameof(SpanDataSlim)}, or to {nameof(sNotSentSpanDataProperties)}."
        );

        var span = Otlp.Span(
            spanId: Otlp.CHILD_SPAN_ID,
            parentSpanId: Otlp.ROOT_SPAN_ID,
            name: "sample span",
            startMs: 5,
            durationMs: 20,
            status: StatusCode.Error,
            kind: SpanKind.Producer
        );
        span.Status.Message = "sample status message";
        span.Attributes.Add(Otlp.Attribute("span.key", "span value"));
        span.Events.Add(new Event() { Name = "sample event" });
        span.Links.Add(new Link() { SpanId = Otlp.Bytes(EARLIEST_SPAN_ID) });

        this.Receive(span, Otlp.Span(traceId: Otlp.OTHER_TRACE_ID));
        this.RenderTraceView();
        this.WaitForSends(fullSends: 1, newSpanSends: 0);

        var storedProperty = typeof(SpanData).GetProperty(propertyName)!;
        var storedValue = storedProperty.GetValue(this.GetOnlySpan(Otlp.TRACE_ID));
        var plainValue = storedProperty.GetValue(this.GetOnlySpan(Otlp.OTHER_TRACE_ID));
        var sentValue = sentProperty.GetValue(Assert.Single(GetData(this.FullSends[0]).Spans));

        // An empty value could match even if the component never copied the property.
        // If this fails for a new property, set that property on the span above.
        Assert.NotEqual(plainValue, storedValue);

        Assert.Equal(storedValue, sentValue);
    }

    [Fact]
    public void LiveUpdate_SendsOnlyTheNewSpans()
    {
        this.Receive(Otlp.Span());
        this.RenderTraceView();
        this.WaitForSends(fullSends: 1, newSpanSends: 0);
        this.AssertEverySpanSent(Otlp.TRACE_ID, Otlp.ROOT_SPAN_ID);

        this.Receive(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID, startMs: 1));
        this.WaitForSends(fullSends: 1, newSpanSends: 1);
        this.AssertNewSpansSent(previousSpanCount: 1, Otlp.CHILD_SPAN_ID);

        // Starts before the spans that were already sent, so it isn't at the end of the trace's spans.
        this.Receive(Otlp.Span(spanId: EARLIEST_SPAN_ID, startMs: -1));
        this.WaitForSends(fullSends: 1, newSpanSends: 2);
        this.AssertNewSpansSent(previousSpanCount: 2, EARLIEST_SPAN_ID);
    }

    [Fact]
    public void LiveUpdate_SendsTheMaxDurationOfEverySpanNameInTheTrace()
    {
        this.Receive(Otlp.Span(name: "first", durationMs: 10));
        this.RenderTraceView();

        // Raises the max duration of the name "first".
        // The update below has no span with that name, but it still has to include the new duration.
        this.Receive(Otlp.Span(traceId: Otlp.OTHER_TRACE_ID, name: "first", durationMs: 30));
        this.Receive(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID, name: "second", durationMs: 20));

        this.WaitForSends(fullSends: 1, newSpanSends: 1);
        this.AssertNewSpansSent(previousSpanCount: 1, Otlp.CHILD_SPAN_ID);
        Assert.Equivalent(
            new Dictionary<string, double>() { ["first"] = 30, ["second"] = 20 },
            GetData(this.NewSpanSends[^1]).MaxSpanDurationMsByName,
            strict: true
        );
    }

    [Fact]
    public void Render_SendsNothingWithoutNewSpans()
    {
        this.Receive(Otlp.Span());
        var view = this.RenderTraceView();

        view.Render();

        Assert.Equal(2, view.RenderCount);
        this.WaitForSends(fullSends: 1, newSpanSends: 0);
    }

    [Fact]
    public void SwitchingTrace_SendsEverySpan()
    {
        this.Receive(
            Otlp.Span(),
            Otlp.Span(traceId: Otlp.OTHER_TRACE_ID),
            Otlp.Span(traceId: Otlp.OTHER_TRACE_ID, spanId: Otlp.CHILD_SPAN_ID)
        );
        var view = this.RenderTraceView();

        view.Render(parameters => parameters.Add(p => p.TraceId, Otlp.OTHER_TRACE_ID));

        this.WaitForSends(fullSends: 2, newSpanSends: 0);
        this.AssertEverySpanSent(
            Otlp.OTHER_TRACE_ID,
            Otlp.ROOT_SPAN_ID,
            Otlp.CHILD_SPAN_ID
        );
    }

    [Fact]
    public void RemovedTraceReceivedAgain_SendsEverySpan()
    {
        this.Receive(Otlp.Span());
        var view = this.RenderTraceView();

        this.RemoveTrace();
        this.Time.Advance(sRefreshInterval);
        view.WaitForAssertion(() => Assert.Contains("Unknown Trace", view.Markup, StringComparison.Ordinal));

        this.Receive(Otlp.Span(), Otlp.Span(spanId: Otlp.CHILD_SPAN_ID));

        this.WaitForSends(fullSends: 2, newSpanSends: 0);
        this.AssertEverySpanSent(
            Otlp.TRACE_ID,
            Otlp.ROOT_SPAN_ID,
            Otlp.CHILD_SPAN_ID
        );
    }

    [Fact]
    public void RemovedTraceReceivedAgain_SendsEverySpanWhenTheRemovalWasNeverRendered()
    {
        this.Receive(Otlp.Span());
        var view = this.RenderTraceView();

        // The component renders this span immediately, which starts a refresh interval.
        // The changes below wait for the end of that interval and share a render.
        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID)));
        this.WaitForSends(fullSends: 1, newSpanSends: 1);
        var renderCount = view.RenderCount;

        this.RemoveTrace();
        this.Receive(Otlp.Span(), Otlp.Span(spanId: EARLIEST_SPAN_ID, startMs: -1));

        this.WaitForSends(fullSends: 2, newSpanSends: 1);
        this.AssertEverySpanSent(
            Otlp.TRACE_ID,
            EARLIEST_SPAN_ID,
            Otlp.ROOT_SPAN_ID
        );
        Assert.Equal(renderCount + 1, view.RenderCount);
    }

    [Fact]
    public void LostUpdate_IsFollowedByEverySpan()
    {
        this.Receive(Otlp.Span());
        this.RenderTraceView();

        this.AddSpansHandler.SetResult(false);
        this.Receive(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID, startMs: 1));

        this.WaitForSends(fullSends: 2, newSpanSends: 1);
        this.AssertNewSpansSent(previousSpanCount: 1, Otlp.CHILD_SPAN_ID);
        this.AssertEverySpanSent(Otlp.TRACE_ID, Otlp.ROOT_SPAN_ID, Otlp.CHILD_SPAN_ID);

        this.AddSpansHandler.SetResult(true);
        this.Receive(Otlp.Span(spanId: EARLIEST_SPAN_ID, startMs: -1));
        this.WaitForSends(fullSends: 2, newSpanSends: 2);
        this.AssertNewSpansSent(previousSpanCount: 2, EARLIEST_SPAN_ID);
    }

    [Fact]
    public void LiveUpdate_SendsOnlyTheNewSpansWhileThePreviousUpdateIsPending()
    {
        this.Receive(Otlp.Span());
        this.RenderTraceView();

        this.SetUpPendingAddSpans();
        this.Receive(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID, startMs: 1));
        this.WaitForSends(fullSends: 1, newSpanSends: 1);

        this.Receive(Otlp.Span(spanId: EARLIEST_SPAN_ID, startMs: -1));
        this.WaitForSends(fullSends: 1, newSpanSends: 2);
        this.AssertNewSpansSent(previousSpanCount: 2, EARLIEST_SPAN_ID);
    }

    [Fact]
    public void LostUpdate_IsFollowedByEverySpanOfATraceSwitchedToMeanwhile()
    {
        this.Receive(Otlp.Span(), Otlp.Span(traceId: Otlp.OTHER_TRACE_ID));
        var view = this.RenderTraceView();

        var addSpans = this.SetUpPendingAddSpans();
        this.Receive(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID, startMs: 1));
        view.Render(parameters => parameters.Add(p => p.TraceId, Otlp.OTHER_TRACE_ID));
        this.WaitForSends(fullSends: 2, newSpanSends: 1);

        addSpans.SetResult(false);

        this.WaitForSends(fullSends: 3, newSpanSends: 1);
        this.AssertEverySpanSent(Otlp.OTHER_TRACE_ID, Otlp.ROOT_SPAN_ID);
    }

    /// <summary>
    /// Makes calls to addSpans wait until the test sets a result on the returned handler.
    /// </summary>
    private JSRuntimeInvocationHandler<bool> SetUpPendingAddSpans() =>
        this.ViewerModule.Setup<bool>("addSpans", _ => true);

    /// <summary>
    /// Adds the spans to the repository, then ends the refresh interval.
    /// The component has either rendered them already or renders them when the interval ends.
    /// </summary>
    private void Receive(params OtlpSpan[] spans)
    {
        this.Traces.ProcessTraces(Otlp.Request(spans));
        this.Time.Advance(sRefreshInterval);
    }

    private SpanData GetOnlySpan(string traceId) =>
        Assert.Single(this.Traces.TryGetTrace(traceId)!.Spans);

    private void RemoveTrace() =>
        this.Traces.RemoveTrace(this.Traces.TryGetTrace(Otlp.TRACE_ID)!);

    /// <summary>
    /// Waits until the component has called each viewer function the given number of times in total.
    /// Fails the test if it hasn't after a few seconds, or if it has called one of them more often.
    /// </summary>
    private void WaitForSends(int fullSends, int newSpanSends)
    {
        // Polls because the component sends spans after it renders.
        // bUnit's WaitForAssertion only checks when it is called and during each render, so it can miss a send.
        SpinWait.SpinUntil(
            () => (this.FullSends.Count, this.NewSpanSends.Count) == (fullSends, newSpanSends),
            TimeSpan.FromSeconds(5)
        );

        Assert.Equal((fullSends, newSpanSends), (this.FullSends.Count, this.NewSpanSends.Count));
    }

    /// <summary>
    /// Checks the contents of the latest call to initialize, which sends every span.
    /// </summary>
    private void AssertEverySpanSent(string traceId, params string[] spanIds)
    {
        var data = GetData(this.FullSends[^1]);

        Assert.Equal(traceId, data.TraceId);
        Assert.Equal(spanIds, data.Spans.Select(span => span.Id));
    }

    /// <summary>
    /// Checks the contents of the latest call to addSpans, which sends only new spans.
    /// </summary>
    private void AssertNewSpansSent(int previousSpanCount, params string[] spanIds)
    {
        var send = this.NewSpanSends[^1];
        var data = GetData(send);

        Assert.Equal(Otlp.TRACE_ID, data.TraceId);
        Assert.Equal(spanIds, data.Spans.Select(span => span.Id));
        Assert.Equal(previousSpanCount, send.Arguments[2]);
    }

    private static TraceViewData GetData(JSRuntimeInvocation send) =>
        Assert.IsType<TraceViewData>(send.Arguments[1]);
}

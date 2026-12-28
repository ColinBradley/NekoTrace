namespace NekoTrace.Tests.UI;

using Bunit;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.UI.Components;
using Xunit;
using OtlpSpan = OpenTelemetry.Proto.Trace.V1.Span;

/// <summary>
/// Checks which spans the component sends to the trace viewer in the browser.
/// </summary>
public sealed class TraceViewComponentTests : TelemetryUITestBase
{
    private const string EARLIEST_SPAN_ID = "1111111111111111";

    private static readonly TimeSpan sRefreshInterval =
        TimeSpan.FromMilliseconds(LiveComponentBase.REFRESH_INTERVAL_MS);

    private IReadOnlyList<JSRuntimeInvocation> FullSends => this.ViewerModule.Invocations["initialize"];

    private IReadOnlyList<JSRuntimeInvocation> NewSpanSends => this.ViewerModule.Invocations["addSpans"];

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

        // Raises the first span's max duration without adding that span name to the update.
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
    public void ResendingARemovedTrace_SendsEverySpan()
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
    public void ResendingARemovedTrace_SendsEverySpanWhenTheRemovalWasNeverRendered()
    {
        this.Receive(Otlp.Span());
        var view = this.RenderTraceView();

        // Renders immediately, so the changes below wait for the end of the refresh interval and share a render.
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

    /// <summary>
    /// Adds the spans to the repository, then ends the refresh interval.
    /// The component has either rendered them already or renders them when the interval ends.
    /// </summary>
    private void Receive(params OtlpSpan[] spans)
    {
        this.Traces.ProcessTraces(Otlp.Request(spans));
        this.Time.Advance(sRefreshInterval);
    }

    private void RemoveTrace() =>
        this.Traces.RemoveTrace(this.Traces.TryGetTrace(Otlp.TRACE_ID)!);

    /// <summary>
    /// Waits until the component has called each viewer function the given number of times in total.
    /// </summary>
    private void WaitForSends(int fullSends, int newSpanSends)
    {
        // Polls because bUnit's WaitForAssertion only checks as the component renders, and the sends come after that.
        SpinWait.SpinUntil(
            () => (this.FullSends.Count, this.NewSpanSends.Count) == (fullSends, newSpanSends),
            TimeSpan.FromSeconds(5)
        );

        Assert.Equal((fullSends, newSpanSends), (this.FullSends.Count, this.NewSpanSends.Count));
    }

    /// <summary>
    /// Checks the contents of the latest full send.
    /// </summary>
    private void AssertEverySpanSent(string traceId, params string[] spanIds)
    {
        var data = GetData(this.FullSends[^1]);

        Assert.Equal(traceId, data.TraceId);
        Assert.Equal(spanIds, data.Spans.Select(span => span.Id));
    }

    /// <summary>
    /// Checks the contents of the latest send of new spans.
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

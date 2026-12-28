namespace NekoTrace.Tests.UI;

using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using NekoTrace.Web.UI.Components;
using NekoTrace.Web.UI.Pages;
using NekoTrace.Web.UI.Pages.Spans;
using Xunit;

/// <summary>
/// Checks that each component that shows traces renders the spans that arrive while it is open.
/// </summary>
public sealed class LiveUpdateTests : BunitContext
{
    public LiveUpdateTests()
    {
        this.JSInterop.Mode = JSRuntimeMode.Loose;

        this.Services.AddHttpContextAccessor();
        this.Services.AddScoped<BrowserTimeZone>();
        this.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());

        // A factory, because the service provider only disposes the instances that it creates.
        this.Services.AddSingleton(_ => Fake.TracesRepository());
    }

    private TracesRepository Traces => this.Services.GetRequiredService<TracesRepository>();

    [Fact]
    public void Home_ShowsANewTrace()
    {
        var page = this.Render<Home>();

        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span()));

        page.WaitForAssertion(() => Assert.Contains("1 traces", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void SpansPage_ShowsANewSpanName()
    {
        var page = this.Render<SpansPage>();

        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span()));

        page.WaitForAssertion(() => Assert.Contains("1 span names", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void SpanPage_ShowsANewSpan()
    {
        var page = this.Render<SpanPage>(parameters => parameters.Add(p => p.SpanName, "span"));

        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span()));

        page.WaitForAssertion(() => Assert.Contains("1 spans", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void TraceViewComponent_ShowsANewSpan()
    {
        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span()));
        var view = this.RenderTraceView();

        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID)));

        view.WaitForAssertion(() => Assert.Contains("2 spans", view.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void TraceViewComponent_IgnoresOtherTraces()
    {
        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span()));
        var view = this.RenderTraceView();
        var renderCount = view.RenderCount;

        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span(traceId: Otlp.OTHER_TRACE_ID)));
        this.Traces.ProcessTraces(Otlp.Request(Otlp.Span(spanId: Otlp.CHILD_SPAN_ID)));

        view.WaitForAssertion(() => Assert.Contains("2 spans", view.Markup, StringComparison.Ordinal));
        Assert.Equal(renderCount + 1, view.RenderCount);
    }

    private IRenderedComponent<TraceViewComponent> RenderTraceView() =>
        this.Render<TraceViewComponent>(parameters => parameters.Add(p => p.TraceId, Otlp.TRACE_ID));
}

namespace NekoTrace.Tests.UI;

using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using NekoTrace.Web.UI.Pages.Spans;
using Xunit;

public sealed class SpanPageTests : BunitContext
{
    public SpanPageTests()
    {
        this.JSInterop.Mode = JSRuntimeMode.Loose;

        this.Services.AddHttpContextAccessor();
        this.Services.AddScoped<BrowserTimeZone>();
        this.Services.AddSingleton(TimeProvider.System);

        // A factory, because the service provider only disposes the instances that it creates.
        this.Services.AddSingleton(_ => Fake.TracesRepository());
    }

    [Fact]
    public void ListsSpansOfDifferentTracesThatShareAnId()
    {
        var traces = this.Services.GetRequiredService<TracesRepository>();
        traces.ProcessTraces(
            Otlp.Request(Otlp.Span(startMs: 100), Otlp.Span(traceId: Otlp.OTHER_TRACE_ID, startMs: 100))
        );

        var page = this.Render<SpanPage>(parameters => parameters.Add(p => p.SpanName, "span"));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("a.row-link").Count));

        // Blazor only compares the keys of rows once they move.
        // One new span sorts first and the other sorts last, so the rows move whichever way they are sorted.
        traces.ProcessTraces(
            Otlp.Request(
                Otlp.Span(spanId: "1111111111111111", startMs: 0),
                Otlp.Span(spanId: "2222222222222222", startMs: 200)
            )
        );

        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll("a.row-link").Count));
    }
}

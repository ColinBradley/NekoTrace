namespace NekoTrace.Tests.UI;

using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using NekoTrace.Web.UI.Components;

/// <summary>
/// The services and JavaScript stubs that the pages and the trace view need.
/// </summary>
public abstract class TelemetryUITestBase : BunitContext
{
    protected TelemetryUITestBase()
    {
        this.JSInterop.Mode = JSRuntimeMode.Loose;

        this.ViewerModule = this.JSInterop.SetupModule("/js/traceViewInterop.js");
        this.ViewerModule.Mode = JSRuntimeMode.Loose;

        // The loose mode's default answer is false, which would tell the component that the viewer missed an update.
        this.AddSpansHandler = this.ViewerModule.Setup<bool>("addSpans", _ => true);
        this.AddSpansHandler.SetResult(true);

        this.Services.AddHttpContextAccessor();
        this.Services.AddScoped<BrowserTimeZone>();
        this.Services.AddSingleton<TimeProvider>(this.Time);

        // A factory, because the service provider only disposes the instances that it creates.
        this.Services.AddSingleton(_ => Fake.TracesRepository());
    }

    protected FakeTimeProvider Time { get; } = new();

    protected BunitJSModuleInterop ViewerModule { get; }

    protected JSRuntimeInvocationHandler<bool> AddSpansHandler { get; }

    // Private protected because TracesRepository's members that tests call are internal.
    private protected TracesRepository Traces => this.Services.GetRequiredService<TracesRepository>();

    private protected IRenderedComponent<TraceViewComponent> RenderTraceView() =>
        this.Render<TraceViewComponent>(parameters => parameters.Add(p => p.TraceId, Otlp.TRACE_ID));
}

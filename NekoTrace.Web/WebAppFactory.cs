namespace NekoTrace.Web;

using ApexCharts;
using NekoTrace.Web.Analysis;
using NekoTrace.Web.Mcp;
using NekoTrace.Web.Repositories.Metrics;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using NekoTrace.Web.UI;
using System.Globalization;

/// <summary>
/// Creates the web app, which serves the UI, the read API and the MCP server.
/// </summary>
internal static class WebAppFactory
{
    /// <summary>
    /// Registers the web app's services on <paramref name="builder"/>, then builds the app and maps its endpoints.
    /// The caller chooses the ports and starts the app.
    /// </summary>
    public static WebApplication Create(
        WebApplicationBuilder builder,
        TracesRepository traces,
        MetricsRepository metrics
    )
    {
        builder.Services.AddSingleton(traces);
        builder.Services.AddSingleton(metrics);
        builder.Services.AddSingleton<TraceViews>();
        builder.Services.AddSingleton(TimeProvider.System);

        builder.Services.AddApexCharts();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<BrowserTimeZone>();
        builder.Services.AddScoped<BrowserTheme>();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddControllers();

        // Served in process on the web host rather than as a separate stdio binary: NekoTrace is already a
        // server, so there is nothing extra to run and configuring a client is one URL.
        builder.Services
            .AddMcpServer(options => options.ServerInstructions = McpInstructions.Build())
            .WithHttpTransport()
            .WithTools<TraceTools>();

        var webApp = builder.Build();

        if (webApp.Environment.IsDevelopment())
        {
            // Removes the caching headers, so that a reload always gets the current files in wwwroot.
            // MapStaticAssets compares these headers with the file as it was built,
            // so it would otherwise answer "not modified" for a file that has changed since the build.
            webApp.Use(
                (context, next) =>
                {
                    context.Request.Headers.IfNoneMatch = default;
                    context.Request.Headers.IfModifiedSince = default;

                    return next(context);
                }
            );
        }

        var supportedCultures = CultureInfo
            .GetCultures(CultureTypes.SpecificCultures)
            .Select(c => c.Name)
            .ToArray();

        webApp.UseRequestLocalization(
            new RequestLocalizationOptions()
                .AddSupportedCultures(supportedCultures)
                .AddSupportedUICultures(supportedCultures)
        );

        webApp.UseAntiforgery();

        webApp.MapStaticAssets();
        webApp.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        webApp.MapControllers();
        webApp.MapMcp("/mcp");

        return webApp;
    }
}

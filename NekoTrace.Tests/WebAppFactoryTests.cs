namespace NekoTrace.Tests;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using NekoTrace.Tests.TestData;
using NekoTrace.Web;
using NekoTrace.Web.Repositories.Metrics;
using NekoTrace.Web.Repositories.Traces;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// Checks that the web app serves every page and the read API, with the services that <see cref="WebAppFactory"/> registers.
/// The app runs on an in-memory server, so it opens no ports.
/// </summary>
public sealed partial class WebAppFactoryTests : IAsyncLifetime
{
    private static readonly Dictionary<string, string> sRouteValues = new(StringComparer.Ordinal)
    {
        ["TraceId"] = Otlp.TRACE_ID,
        ["SpanName"] = "span",
    };

    private readonly TracesRepository mTraces = Fake.TracesRepository();
    private readonly MetricsRepository mMetrics = new(Fake.Configuration());
    private readonly WebApplication mWebApp;

    public WebAppFactoryTests()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions()
            {
                // The app finds its controllers and static assets by this name.
                // The default is the name of the test project.
                ApplicationName = typeof(WebAppFactory).Assembly.GetName().Name,
                ContentRootPath = AppContext.BaseDirectory,
                // In Development, the developer exception page would turn an exception into a 500 response.
                // In Production, the exception reaches the test.
                EnvironmentName = "Production",
            }
        );
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();

        mWebApp = WebAppFactory.Create(builder, mTraces, mMetrics);
    }

    /// <summary>The path of every page, with <see cref="sRouteValues"/> in place of route parameters.</summary>
    public static TheoryData<string> PagePaths =>
    [
        .. typeof(WebAppFactory).Assembly
            .GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(route => RouteParameter().Replace(route.Template, match => sRouteValues[match.Groups[1].Value])),
    ];

    public async ValueTask InitializeAsync()
    {
        mTraces.ProcessTraces(Otlp.Request(Otlp.Span()));
        mMetrics.ProcessMetrics(Otlp.GaugeRequest());

        await mWebApp.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await mWebApp.DisposeAsync();
        mTraces.Dispose();
        mMetrics.Dispose();
    }

    [Theory]
    [MemberData(nameof(PagePaths))]
    public Task ServesPage(string path) => this.AssertServes(path);

    [Fact]
    public Task ServesReadApi() => this.AssertServes("/api/traces");

    private async Task AssertServes(string path)
    {
        using var client = mWebApp.GetTestClient();
        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [GeneratedRegex(@"\{(.+?)\}")]
    private static partial Regex RouteParameter();
}

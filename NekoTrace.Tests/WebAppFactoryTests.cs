namespace NekoTrace.Tests;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NekoTrace.Tests.TestData;
using NekoTrace.Web;
using NekoTrace.Web.Repositories.Metrics;
using NekoTrace.Web.Repositories.Traces;
using System.Net;
using System.Reflection;
using Xunit;

/// <summary>
/// Checks that the web app serves every page with the services that <see cref="WebAppFactory"/> registers.
/// The app runs on an in-memory server, so it opens no ports.
/// </summary>
public sealed class WebAppFactoryTests : IAsyncLifetime
{
    /// <summary>
    /// A path to request for each page's route template, and some text from the content of that page.
    /// </summary>
    private static readonly Dictionary<string, (string Path, string Content)> sPages = new(StringComparer.Ordinal)
    {
        ["/"] = ("/", "1 traces"),
        ["/spans"] = ("/spans", "1 span names"),
        ["/spans/{SpanName}"] = ("/spans/span", "1 spans"),
        ["/traces/{TraceId}"] = ($"/traces/{Otlp.TRACE_ID}", "1 spans"),
        ["/metrics"] = ("/metrics", "test.gauge"),
        ["/Error"] = ("/Error", "An error occurred"),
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
                // In Development, the developer exception page would turn an exception into a 500 response.
                // In Production, the exception reaches the test.
                EnvironmentName = "Production",
            }
        );

        // Only Development makes these checks by default.
        builder.Host.UseDefaultServiceProvider(options =>
        {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });

        // Keeps the app away from the encryption keys in the user's profile.
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "test-keys")));

        builder.Logging.ClearProviders();

        // Finds the assets in the source folders, because a build doesn't copy them to its output.
        builder.WebHost.UseStaticWebAssets();
        builder.WebHost.UseTestServer();

        mWebApp = WebAppFactory.Create(builder, mTraces, mMetrics);
    }

    /// <summary>The route template of every page in the web app.</summary>
    public static TheoryData<string> PageTemplates =>
    [
        .. typeof(WebAppFactory).Assembly
            .GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(route => route.Template),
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
    [MemberData(nameof(PageTemplates))]
    public async Task ServesPage(string template)
    {
        Assert.True(sPages.TryGetValue(template, out var page), $"Add {template} to {nameof(sPages)}.");

        Assert.Contains(page.Content, await this.Get(page.Path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServesTraceList() =>
        Assert.Contains(Otlp.TRACE_ID, await this.Get("/api/traces"), StringComparison.Ordinal);

    [Fact]
    public async Task ServesStaticAssets() =>
        Assert.NotEmpty(await this.Get("/app.css"));

    /// <summary>
    /// Covers the components that a page only renders in the browser, such as those in the rows of a virtualized grid.
    /// </summary>
    [Fact]
    public void RegistersEveryServiceThatComponentsInject()
    {
        using var scope = mWebApp.Services.CreateScope();

        var missing = typeof(WebAppFactory).Assembly
            .GetTypes()
            .Where(type => type.IsAssignableTo(typeof(IComponent)))
            .SelectMany(type =>
                type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            )
            .Where(property => property.IsDefined(typeof(InjectAttribute)))
            .Where(property => scope.ServiceProvider.GetService(property.PropertyType) is null)
            .Select(property => $"{property.DeclaringType?.Name}.{property.Name}")
            .Distinct();

        Assert.Empty(missing);
    }

    private async Task<string> Get(string path)
    {
        using var client = mWebApp.GetTestClient();
        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}

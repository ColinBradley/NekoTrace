using Microsoft.AspNetCore.Server.Kestrel.Core;
using NekoTrace.Web;
using NekoTrace.Web.Configuration;
using NekoTrace.Web.Endpoints;
using NekoTrace.Web.GrpcServices;
using NekoTrace.Web.Repositories.Metrics;
using NekoTrace.Web.Repositories.Traces;

var configFilePath = Path.Combine(
    Environment.GetFolderPath(
        Environment.SpecialFolder.Personal,
        Environment.SpecialFolderOption.DoNotVerify
    ),
    ".nekotrace",
    "config.json"
);

Console.WriteLine($"Config path: {configFilePath}\n");

var webAppBuilder = WebApplication.CreateBuilder(args);
webAppBuilder.Configuration.AddJsonFile(configFilePath, optional: true, reloadOnChange: true);
webAppBuilder.Configuration.AddUserSecrets<Program>(optional: true, reloadOnChange: true);
// CreateBuilder already added environment variables and the command line, but the files above override them.
// Adding them again makes environment variables override the files, and the command line override everything.
webAppBuilder.Configuration.AddEnvironmentVariables();
webAppBuilder.Configuration.AddCommandLine(args);

var nekoTraceConfigurationSection = webAppBuilder.Configuration.GetSection("NekoTrace");
webAppBuilder.Services.Configure<NekoTraceConfiguration>(nekoTraceConfigurationSection);
var nekoTraceConfiguration = new NekoTraceConfiguration();
nekoTraceConfigurationSection.Bind(nekoTraceConfiguration);

using var traces = new TracesRepository(webAppBuilder.Configuration);
using var metrics = new MetricsRepository(webAppBuilder.Configuration);
await using var traceDiskWriter = new TraceDiskWriter(traces, webAppBuilder.Configuration);

var collectorAppTask = Task.Run(async () =>
{
    var collectorAppBuilder = WebApplication.CreateBuilder(args);
    collectorAppBuilder.Configuration.Sources.Clear();

    collectorAppBuilder.Logging.AddSimpleConsole(options =>
    {
        options.TimestampFormat = "[HH:mm:ss] Collec\\tor: ";
    });

    // Remove pointless message about not having any app parts
    collectorAppBuilder.Logging.AddFilter(
        "Microsoft.AspNetCore.Mvc.Infrastructure.DefaultActionDescriptorCollectionProvider",
        LogLevel.Warning
    );

    collectorAppBuilder.Services.AddGrpc();

    collectorAppBuilder.Services.AddSingleton(traces);
    collectorAppBuilder.Services.AddSingleton(metrics);

    collectorAppBuilder.WebHost.ConfigureKestrel(
        o =>
        {
            o.ListenAnyIP(
                nekoTraceConfiguration.GrpcCollectionPort,
                c => c.Protocols = HttpProtocols.Http2
            );

            o.ListenAnyIP(
                nekoTraceConfiguration.HttpCollectionPort,
                c => c.Protocols = HttpProtocols.Http1
            );

            o.AllowSynchronousIO = true;
        }
    );

    var collectorApp = collectorAppBuilder.Build();

    collectorApp.MapGrpcService<LogsServiceImplementation>();
    collectorApp.MapGrpcService<MetricsServiceImplementation>();
    collectorApp.MapGrpcService<ProfilesServiceImplementation>();
    collectorApp.MapGrpcService<TraceServiceImplementation>();

    collectorApp.MapOtlpHttpEndpoints(traces, metrics);

    await collectorApp.RunAsync();
});

var webAppTask = Task.Run(async () =>
{
    webAppBuilder.Logging.AddSimpleConsole(options =>
    {
        options.TimestampFormat = "[HH:mm:ss] Web: ";
    });

    webAppBuilder.WebHost.ConfigureKestrel(
        o =>
        {
            o.ListenAnyIP(nekoTraceConfiguration.WebApplicationPort);
        }
    );

    var webApp = WebAppFactory.Create(webAppBuilder, traces, metrics);

    webApp.Lifetime.ApplicationStarted.Register(
        () =>
        {
            Console.WriteLine($"\nBrowse here: http://localhost:{nekoTraceConfiguration.WebApplicationPort}");
        }
    );

    await webApp.RunAsync();
});

_ = traceDiskWriter.Start();

#pragma warning disable CA1031 // Do not catch general exception types
try
{
    // The second await rethrows the exception of an app that failed.
    await await Task.WhenAny(collectorAppTask, webAppTask);

    return 0;
}
catch (Exception ex)
{
    // An unhandled exception would abort the process, which looks like a segmentation fault (exit code 139) in Docker.
    await Console.Error.WriteLineAsync(ex.ToString());

    return 1;
}
#pragma warning restore CA1031

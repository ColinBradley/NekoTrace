namespace NekoTrace.Tests;

using Microsoft.Extensions.Configuration.UserSecrets;
using NekoTrace.Web.Configuration;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

/// <summary>
/// Checks how the NekoTrace process ends, by running the built executable.
/// </summary>
/// <remarks>
/// Changing the home directory hides the user's <c>config.json</c> and user secrets, except on Windows.
/// The settings passed here override both files.
/// </remarks>
public sealed class ProgramTests : IDisposable
{
    private const int TIMEOUT = 30_000;
    private const string INVALID_LOG_LEVEL = "NotALogLevel";

    private readonly DirectoryInfo mHome = Directory.CreateTempSubdirectory("nekotrace-tests-");

    public void Dispose()
    {
        mHome.Delete(recursive: true);
    }

    /// <summary>
    /// The web app fails before it has a logger, so only <c>Program.cs</c> can report the error.
    /// </summary>
    [Fact(Timeout = TIMEOUT)]
    public async Task ReportsWebAppStartupFailure() =>
        // Only the web app reads its logging settings from the command line.
        await this.AssertFails($"--Logging:LogLevel:Default={INVALID_LOG_LEVEL}", INVALID_LOG_LEVEL);

    [Fact(Timeout = TIMEOUT)]
    public async Task ReportsCollectorStartupFailure() =>
        await this.AssertFails("--NekoTrace:GrpcCollectionPort=70000", "(Parameter 'port')");

    [Theory(Timeout = TIMEOUT)]
    [InlineData("GrpcCollectionPort")]
    [InlineData("WebApplicationPort")]
    public async Task ReportsPortInUse(string setting)
    {
        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        await this.AssertFails($"--NekoTrace:{setting}={port}", "address already in use");
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task ReadsConfigFile()
    {
        await this.WriteConfigFile();

        await AssertFails(this.StartInfo(), "FromConfigFile");
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task UserSecretsOverrideConfigFile()
    {
        await this.WriteConfigFile();
        await this.WriteUserSecrets();

        await AssertFails(this.StartInfo(), "FromUserSecrets");
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task CommandLineOverridesConfigFiles()
    {
        await this.WriteConfigFile();
        await this.WriteUserSecrets();

        await this.AssertFails($"--Logging:LogLevel:Default={INVALID_LOG_LEVEL}", INVALID_LOG_LEVEL);
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task CommandLineOverridesEnvironmentVariable()
    {
        var startInfo = this.StartInfo($"--Logging:LogLevel:Default={INVALID_LOG_LEVEL}");
        startInfo.Environment["Logging__LogLevel__Default"] = "FromEnvironmentVariable";

        await AssertFails(startInfo, INVALID_LOG_LEVEL);
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task EnvironmentVariableOverridesConfigFiles()
    {
        await this.WriteConfigFile();
        await this.WriteUserSecrets();

        var startInfo = this.StartInfo();
        startInfo.Environment["Logging__LogLevel__Default"] = INVALID_LOG_LEVEL;

        await AssertFails(startInfo, INVALID_LOG_LEVEL);
    }

    [Fact(Timeout = TIMEOUT)]
    public async Task ExitsCleanlyWhenAskedToStop()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows can't send SIGTERM to another process.");

        using var process = Process.Start(this.StartInfo())!;

        try
        {
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

            // The collector and the web app each log this line.
            await ReadPastLine(process.StandardOutput, "Application started");
            await ReadPastLine(process.StandardOutput, "Application started");

            process.Signal(PosixSignal.SIGTERM);

            await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Empty(await error);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            process.Kill();
        }
    }

    private static async Task ReadPastLine(StreamReader reader, string text)
    {
        while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                return;
            }
        }

        Assert.Fail($"NekoTrace exited without writing \"{text}\".");
    }

    private Task AssertFails(string arg, string expectedError) =>
        AssertFails(this.StartInfo(arg), expectedError);

    private static async Task AssertFails(ProcessStartInfo startInfo, string expectedError)
    {
        var output = await Process.RunAndCaptureTextAsync(
            startInfo,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(1, output.ExitStatus.ExitCode);
        Assert.Contains(expectedError, output.StandardError, StringComparison.Ordinal);
    }

    private Task WriteConfigFile() =>
        this.WriteLogLevel("Documents/.nekotrace/config.json", "FromConfigFile");

    private Task WriteUserSecrets()
    {
        var id = typeof(NekoTraceConfiguration).Assembly.GetCustomAttribute<UserSecretsIdAttribute>()!.UserSecretsId;

        return this.WriteLogLevel($".microsoft/usersecrets/{id}/secrets.json", "FromUserSecrets");
    }

    /// <summary>
    /// Writes a JSON file that sets the default log level, at a path relative to the home directory.
    /// Skips the test where NekoTrace doesn't look for its config files in the home directory.
    /// </summary>
    private async Task WriteLogLevel(string path, string logLevel)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux finds the config files through the home directory.");

        var file = new FileInfo(Path.Combine(mHome.FullName, path));
        file.Directory!.Create();

        await File.WriteAllTextAsync(
            file.FullName,
            $$"""{ "Logging": { "LogLevel": { "Default": "{{logLevel}}" } } }""",
            TestContext.Current.CancellationToken
        );
    }

    private ProcessStartInfo StartInfo(params string[] args)
    {
        var executable = OperatingSystem.IsWindows() ? "NekoTrace.Web.exe" : "NekoTrace.Web";

        return new ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, executable),
            // Port 0 lets the operating system choose a free port.
            [
                "--NekoTrace:GrpcCollectionPort=0",
                "--NekoTrace:HttpCollectionPort=0",
                "--NekoTrace:WebApplicationPort=0",
                .. args,
            ]
        )
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            KillOnParentExit = true,
            Environment = { ["HOME"] = mHome.FullName },
        };
    }
}

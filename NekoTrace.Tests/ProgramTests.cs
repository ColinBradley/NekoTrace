namespace NekoTrace.Tests;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

/// <summary>
/// Checks how the NekoTrace process ends, by running the built executable.
/// </summary>
/// <remarks>
/// Settings in the user's <c>config.json</c> win over the ones passed here.
/// The tests hide that file by changing the home directory, but Windows ignores the change.
/// </remarks>
public sealed class ProgramTests : IDisposable
{
    private const string INVALID_LOG_LEVEL = "NotALogLevel";

    private static readonly TimeSpan sTimeout = TimeSpan.FromSeconds(30);

    private readonly DirectoryInfo mHome = Directory.CreateTempSubdirectory("nekotrace-tests-");
    private readonly CancellationTokenSource mTimeout =
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    public ProgramTests()
    {
        mTimeout.CancelAfter(sTimeout);
    }

    public void Dispose()
    {
        mTimeout.Dispose();
        mHome.Delete(recursive: true);
    }

    /// <summary>
    /// The web app fails before it has a logger, so nothing but the process itself can report the error.
    /// </summary>
    [Fact]
    public async Task ReportsWebAppStartupFailure()
    {
        // Only the web app reads its logging settings from the command line.
        var output = await Process.RunAndCaptureTextAsync(
            this.StartInfo($"--Logging:LogLevel:Default={INVALID_LOG_LEVEL}"),
            mTimeout.Token
        );

        AssertFailed(output, INVALID_LOG_LEVEL);
    }

    [Fact]
    public async Task ReportsCollectorStartupFailure()
    {
        var output = await Process.RunAndCaptureTextAsync(
            this.StartInfo("--NekoTrace:GrpcCollectionPort=70000"),
            mTimeout.Token
        );

        AssertFailed(output, "(Parameter 'port')");
    }

    [Fact]
    public async Task ExitsCleanlyWhenAskedToStop()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows can't send SIGTERM to another process.");

        using var process = Process.Start(this.StartInfo())!;

        try
        {
            var error = process.StandardError.ReadToEndAsync(mTimeout.Token);

            // The collector and the web app each log this line.
            await ReadPastLine(process.StandardOutput, "Application started");
            await ReadPastLine(process.StandardOutput, "Application started");

            process.Signal(PosixSignal.SIGTERM);

            await process.StandardOutput.ReadToEndAsync(mTimeout.Token);
            await process.WaitForExitAsync(mTimeout.Token);

            Assert.Empty(await error);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            process.Kill();
        }
    }

    private static void AssertFailed(ProcessTextOutput output, string expectedError)
    {
        Assert.False(output.ExitStatus.Canceled, $"NekoTrace was still running after {sTimeout}.");
        Assert.NotEqual(0, output.ExitStatus.ExitCode);
        Assert.Contains(expectedError, output.StandardError, StringComparison.Ordinal);
    }

    private async Task ReadPastLine(StreamReader reader, string text)
    {
        while (await reader.ReadLineAsync(mTimeout.Token) is { } line)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                return;
            }
        }

        Assert.Fail($"NekoTrace exited without writing \"{text}\".");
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
            Environment = { ["HOME"] = mHome.FullName },
        };
    }
}

namespace NekoTrace.Cli;

using System.CommandLine;

internal static class CommandExtensions
{
    /// <summary>
    /// Sets the command's action to open a <see cref="Session"/> and pass it to <paramref name="run"/>.
    /// A <see cref="CliException"/> is written to standard error, and the action returns its exit code.
    /// An <see cref="IOException"/> is written to standard error, and the action returns
    /// <see cref="ExitCodes.REFUSED"/>.
    /// </summary>
    /// <remarks>
    /// Errors go to standard error, because standard output carries only the command's answer.
    /// </remarks>
    public static void SetSessionAction(
        this Command command,
        Func<ParseResult, Session, CancellationToken, Task<int>> run
    )
    {
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            try
            {
                using var session = await Session.OpenAsync(parseResult, cancellationToken);

                return await run(parseResult, session, cancellationToken);
            }
            catch (CliException failure)
            {
                await Console.Error.WriteLineAsync(failure.Message, cancellationToken);

                return failure.ExitCode;
            }
            catch (IOException failure)
            {
                await Console.Error.WriteLineAsync(failure.Message, cancellationToken);

                return ExitCodes.REFUSED;
            }
        });
    }
}

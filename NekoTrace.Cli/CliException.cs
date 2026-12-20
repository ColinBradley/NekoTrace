namespace NekoTrace.Cli;

/// <summary>
/// A failure whose message is ready to show the user, with the exit code the process should return.
/// </summary>
/// <remarks>
/// <see cref="CommandExtensions.SetSessionAction"/> catches it.
/// The message goes to standard error, and the command returns <see cref="ExitCode"/>.
/// The constructors that take no exit code use <see cref="ExitCodes.REFUSED"/>.
/// </remarks>
internal sealed class CliException : Exception
{
    public CliException(string message, int exitCode)
        : base(message)
    {
        this.ExitCode = exitCode;
    }

    public CliException()
        : this(string.Empty, ExitCodes.REFUSED)
    {
    }

    public CliException(string message)
        : this(message, ExitCodes.REFUSED)
    {
    }

    public CliException(string message, Exception innerException)
        : base(message, innerException)
    {
        this.ExitCode = ExitCodes.REFUSED;
    }

    public int ExitCode { get; }
}

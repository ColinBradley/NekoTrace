namespace NekoTrace.Cli;

/// <summary>
/// The process exit codes.
/// A script can use them to tell a refused request from a server that could not be reached.
/// </summary>
internal static class ExitCodes
{
    public const int OK = 0;

    /// <summary>
    /// The request was wrong and was refused.
    /// The server refuses a request such as an unknown trace, an ambiguous span id or a filter it does not accept.
    /// The CLI refuses an option value that it checks itself, such as a time it cannot parse.
    /// System.CommandLine returns the same code for a command line it cannot parse.
    /// The reason is on standard error.
    /// </summary>
    public const int REFUSED = 1;

    /// <summary>
    /// The server address did not answer, because the connection failed or timed out.
    /// Usually NekoTrace is not running.
    /// </summary>
    public const int UNREACHABLE = 2;
}

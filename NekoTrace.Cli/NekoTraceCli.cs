namespace NekoTrace.Cli;

using NekoTrace.Cli.Commands;
using System.CommandLine;

/// <summary>
/// Builds the root command of the CLI, which is an HTTP client for the read API of a running NekoTrace.
/// </summary>
/// <remarks>
/// <para>
/// Each subcommand calls one endpoint, and each option sets one query parameter.
/// </para>
/// <para>
/// The command and option descriptions are the only help that a person or an agent reading <c>--help</c> gets.
/// So each description says what the thing is for and which command to use next.
/// The descriptions use the same words as the MCP tool descriptions, because both describe the same endpoint.
/// Change the two together.
/// </para>
/// </remarks>
internal static class NekoTraceCli
{
    public static RootCommand Create()
    {
        var root = new RootCommand(
            "Ask a running NekoTrace about the traces it has collected.\n"
            + "\n"
            + "NekoTrace is an in-memory OpenTelemetry collector with a web UI. This is a client for its "
            + "read API, so one has to be running: start it and leave it running, then point this at it with "
            + "--server or " + GlobalOptions.SERVER_VARIABLE + " (default " + GlobalOptions.DEFAULT_SERVER
            + "). Nothing is analysed here; the answers are the server's.\n"
            + "\n"
            + "Start with `NekoTrace.Cli traces` for an id, then `NekoTrace.Cli summary <id>`, which is sized to be "
            + "read whole however large the trace is. From there `profile` says where the time went, `tree` "
            + "what happened in what order, `search` finds spans across traces, and `span` opens one up. "
            + "`--file trace.json.gz` uploads a saved trace first, so a file on disk answers all of the same "
            + "questions.\n"
            + "\n"
            + "All times are UTC and all numbers are invariant. There is no option to change either: nothing "
            + "on this side of the wire has a browser to ask what zone to use."
        );

        GlobalOptions.AddTo(root);

        root.Subcommands.Add(TracesCommand.Create());
        root.Subcommands.Add(SummaryCommand.Create());
        root.Subcommands.Add(ProfileCommand.Create());
        root.Subcommands.Add(TreeCommand.Create());
        root.Subcommands.Add(SpanCommand.Create());
        root.Subcommands.Add(SearchCommand.Create());

        return root;
    }
}

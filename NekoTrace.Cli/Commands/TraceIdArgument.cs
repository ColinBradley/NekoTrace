namespace NekoTrace.Cli.Commands;

using System.CommandLine;

/// <summary>
/// The trace id the per-trace commands take, optional because <c>--file</c> can supply it instead.
/// </summary>
/// <remarks>
/// Each command needs its own instance, because System.CommandLine binds a parsed value to the symbol object.
/// One instance added to several commands would hold the state of all of them.
/// </remarks>
internal static class TraceIdArgument
{
    public static Argument<string> Create() =>
        new("traceId")
        {
            Description =
                "Trace id, as listed by `NekoTrace.Cli traces`. Optional when --file is given: the trace in the "
                + "file is then the one meant.",
            Arity = ArgumentArity.ZeroOrOne,
        };
}

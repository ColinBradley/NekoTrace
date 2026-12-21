namespace NekoTrace.Web.Utilities;

internal static class Durations
{
    /// <summary>
    /// Formats a duration in the viewer's culture, such as <c>122.5ms</c>.
    /// The unit is µs, ms or s, whichever suits the size of the value.
    /// The trace viewer's <c>formatDuration</c> uses the same units and number of decimal places.
    /// </summary>
    public static string Format(TimeSpan duration) =>
        FormatMilliseconds(duration.TotalMilliseconds);

    /// <summary>
    /// Formats a number of seconds that someone typed, which can be too large for a <see cref="TimeSpan"/>.
    /// </summary>
    public static string FormatSeconds(double seconds) =>
        FormatMilliseconds(seconds * 1000);

    private static string FormatMilliseconds(double durationMs) =>
        durationMs switch
        {
            < 1 => Math.Round(durationMs * 1000, 1) + "µs",
            >= 1000 => Math.Round(durationMs / 1000, 2) + "s",
            _ => Math.Round(durationMs, 1) + "ms",
        };
}

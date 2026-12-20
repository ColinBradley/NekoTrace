namespace NekoTrace.Web.Analysis.Formatting;

using System.Globalization;

/// <summary>
/// Formats times, counts and percentages for the analysis renderings.
/// </summary>
/// <remarks>
/// <see cref="Duration"/> uses the same µs, ms and s scale as <c>SpanData.DurationText</c>,
/// so durations read the same here as in the rest of NekoTrace.
/// It takes a number of milliseconds rather than a span.
/// </remarks>
internal static class Units
{
    /// <summary>
    /// Formats a duration given in milliseconds, rounded to about three significant figures.
    /// The unit is µs, ms, s or m, whichever suits the size of the value, and is attached to the number.
    /// </summary>
    public static string Duration(double milliseconds) =>
        milliseconds switch
        {
            < 0 => "-" + Duration(-milliseconds),
            < 1 => Math.Round(milliseconds * 1000, 1).ToString(CultureInfo.InvariantCulture) + "µs",
            >= 60_000 => Math.Round(milliseconds / 60_000, 2).ToString(CultureInfo.InvariantCulture) + "m",
            >= 1000 => Math.Round(milliseconds / 1000, 2).ToString(CultureInfo.InvariantCulture) + "s",
            _ => Math.Round(milliseconds, 1).ToString(CultureInfo.InvariantCulture) + "ms",
        };

    /// <summary>
    /// Formats an offset from the start of the trace, with a leading <c>+</c> so it can't be mistaken for a duration.
    /// An offset of zero or less prints as <c>+0</c>.
    /// </summary>
    public static string Offset(double milliseconds) =>
        milliseconds <= 0 ? "+0" : "+" + Duration(milliseconds);

    /// <summary>
    /// Formats milliseconds as a bare number, with no unit and no grouping separator.
    /// It is for <see cref="FlatFormatter"/>'s numeric columns, whose names state the unit.
    /// </summary>
    /// <remarks>
    /// The columns keep to one unit so that <c>sort</c> and <c>awk</c> can compare the values as numbers.
    /// <see cref="Duration"/> picks a unit per value, so its output sorts wrongly.
    /// For example, <c>340ms</c> sorts above <c>1.2s</c>.
    /// </remarks>
    public static string Milliseconds(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Percent(double value) =>
        Math.Round(value, value < 10 ? 1 : 0).ToString(CultureInfo.InvariantCulture) + "%";

    public static string Count(int value) =>
        value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Formats a count with no grouping separator, for <see cref="FlatFormatter"/>'s columns.</summary>
    public static string Number(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats an absolute timestamp in UTC, as ISO 8601 with milliseconds.
    /// </summary>
    /// <remarks>
    /// The output is always UTC because the server can't know the reader's time zone.
    /// The host's zone means nothing in a container.
    /// A caller that knows its own zone can convert the timestamp itself.
    /// The output can be passed unchanged to the <c>startedAfter</c> and <c>startedBefore</c> filters.
    /// </remarks>
    public static string Timestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}

namespace NekoTrace.Cli;

using System.Globalization;

/// <summary>
/// Parses the times that the time filter options take, and converts them to UTC for the server.
/// </summary>
/// <remarks>
/// The CLI parses the times itself because the server ignores a time it cannot parse, without an error.
/// Without the check here, a typo would widen the query instead of failing.
/// A time without an offset is read as UTC, as everywhere else in the API.
/// The result is in the <c>…Z</c> form that NekoTrace prints timestamps in,
/// so a timestamp copied from the output can be passed back unchanged.
/// </remarks>
internal static class Timestamps
{
    public static string? ToUtc(string? value, string option)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (
            !DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed
            )
        )
        {
            throw new CliException(
                option + ": '" + value + "' is not a time this understands. Give it in ISO 8601, as "
                + "'2026-08-09T14:00:00Z' or '2026-08-09'. Without an offset it is read as UTC."
            );
        }

        return parsed.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    }
}

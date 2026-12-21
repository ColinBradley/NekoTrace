namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using System.Globalization;

/// <summary>
/// A duration in a grid, with a bar that compares it with the other durations in the list.
/// </summary>
public sealed partial class DurationCell
{
    [Parameter, EditorRequired]
    public required TimeSpan Duration { get; set; }

    /// <summary>
    /// The duration that fills the bar, from <see cref="GetFullBarDuration"/>.
    /// </summary>
    [Parameter, EditorRequired]
    public required TimeSpan FullBarDuration { get; set; }

    /// <summary>
    /// How much of the bar to fill, from 0 to 1.
    /// CSS reads the number, so it has to be formatted the same way in every culture.
    /// </summary>
    private string Share =>
        (this.FullBarDuration > TimeSpan.Zero ? Math.Min(1, this.Duration / this.FullBarDuration) : 0)
            .ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets the duration that fills a bar, which is the 95th percentile of <paramref name="durations"/>.
    /// The longest duration isn't used, because a single very long one would leave every other bar too short to see.
    /// Returns zero when there are no durations.
    /// </summary>
    public static TimeSpan GetFullBarDuration(IEnumerable<TimeSpan> durations)
    {
        TimeSpan[] ordered = [.. durations.Order()];

        return ordered.Length is 0
            ? TimeSpan.Zero
            : ordered[(int)((ordered.Length - 1) * 0.95)];
    }
}

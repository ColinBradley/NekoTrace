namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using NekoTrace.Web.Utilities;
using System.Globalization;

/// <summary>
/// Draws how the durations of a group of spans are spread, on a logarithmic scale.
/// The thin line runs from the fastest span to the slowest.
/// The thick line runs from the median to the 95th percentile.
/// The dot marks the median.
/// </summary>
public sealed partial class DurationSpread
{
    // The shortest duration that the scale can show.
    // Anything shorter is drawn as if it took this long, because a logarithmic scale has no place for zero.
    private const double SHORTEST_MS = 0.0001;

    [Parameter, EditorRequired]
    public required string Href { get; set; }

    /// <summary>
    /// The duration at the left end of the scale.
    /// It has to be the same in every row, so that the rows can be compared.
    /// </summary>
    [Parameter, EditorRequired]
    public required double ScaleMinMs { get; set; }

    /// <summary>
    /// The duration at the right end of the scale.
    /// It has to be the same in every row, so that the rows can be compared.
    /// </summary>
    [Parameter, EditorRequired]
    public required double ScaleMaxMs { get; set; }

    [Parameter, EditorRequired]
    public required int Count { get; set; }

    [Parameter, EditorRequired]
    public required double MinMs { get; set; }

    [Parameter, EditorRequired]
    public required double MedianMs { get; set; }

    [Parameter, EditorRequired]
    public required double P95Ms { get; set; }

    [Parameter, EditorRequired]
    public required double MaxMs { get; set; }

    private string Description =>
        this.Count is 1
            ? $"One span, {Format(this.MedianMs)}"
            : $"Fastest {Format(this.MinMs)}, median {Format(this.MedianMs)}, 95% within {Format(this.P95Ms)}, slowest {Format(this.MaxMs)}";

    private static string Format(double milliseconds) =>
        Durations.Format(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>
    /// The horizontal position of a duration, as a percentage of the drawing's width.
    /// SVG reads the number, so it has to be formatted the same way in every culture.
    /// </summary>
    private string GetPosition(double milliseconds)
    {
        var start = Math.Log(Math.Max(this.ScaleMinMs, SHORTEST_MS));
        var length = Math.Log(Math.Max(this.ScaleMaxMs, SHORTEST_MS)) - start;

        var share = length > 0
            ? (Math.Log(Math.Max(milliseconds, SHORTEST_MS)) - start) / length
            : 0.5;

        return (share * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
    }
}

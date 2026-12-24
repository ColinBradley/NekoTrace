namespace NekoTrace.Web.UI.Pages.Spans;

using System.Globalization;

/// <summary>
/// An attribute value in a grid column, where spans can have values of different types.
/// Missing values sort first, then numbers by size, then everything else by its text.
/// </summary>
internal sealed record AttributeCell : IComparable<AttributeCell>
{
    public required object? Value { get; init; }

    private bool IsNumber => this.Value is long or double;

    public int CompareTo(AttributeCell? other) =>
        (this.Value, other?.Value) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            (long left, long right) => left.CompareTo(right),
            _ when this.IsNumber && other.IsNumber => this.ToDouble().CompareTo(other.ToDouble()),
            _ when this.IsNumber => -1,
            _ when other.IsNumber => 1,
#pragma warning disable CA1309 // Use ordinal string comparison
            // The order is for the viewer to read, so it follows the viewer's culture.
            _ => string.Compare(this.ToString(), other.ToString(), StringComparison.CurrentCulture),
#pragma warning restore CA1309
        };

    /// <summary>The text that the grid shows.</summary>
    public override string? ToString() => this.Value?.ToString();

    private double ToDouble() => Convert.ToDouble(this.Value, CultureInfo.InvariantCulture);
}

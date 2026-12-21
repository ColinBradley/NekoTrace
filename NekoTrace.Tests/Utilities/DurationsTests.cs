namespace NekoTrace.Tests.Utilities;

using NekoTrace.Web.Utilities;
using System.Globalization;
using Xunit;

public sealed class DurationsTests
{
    [Theory]
    [InlineData(0, "0µs")]
    [InlineData(0.0123, "12.3µs")]
    [InlineData(1, "1ms")]
    [InlineData(122.508, "122.5ms")]
    [InlineData(1000, "1s")]
    [InlineData(45_264, "45.26s")]
    public void Format_PicksTheUnitThatSuitsTheSize(double milliseconds, string expected) =>
        Assert.Equal(expected, FormatIn(CultureInfo.InvariantCulture, milliseconds));

    [Fact]
    public void Format_UsesTheViewersCulture() =>
        Assert.Equal("122,5ms", FormatIn(new CultureInfo("de-DE"), 122.508));

    [Theory]
    [InlineData(0.3)]
    [InlineData(1e12)]
    [InlineData(double.MaxValue)]
    [InlineData(double.NaN)]
    public void FormatSeconds_TakesAnyNumber(double seconds) =>
        Assert.NotEmpty(Durations.FormatSeconds(seconds));

    private static string FormatIn(CultureInfo culture, double milliseconds)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;

        try
        {
            return Durations.Format(TimeSpan.FromMilliseconds(milliseconds));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}

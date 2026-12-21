namespace NekoTrace.Tests.UI;

using NekoTrace.Web.UI.Components;
using Xunit;

public sealed class DurationCellTests
{
    [Fact]
    public void GetFullBarDuration_IgnoresTheSlowestFewDurations()
    {
        var durations = Enumerable.Range(1, 99)
            .Select(i => TimeSpan.FromMilliseconds(i))
            .Append(TimeSpan.FromMinutes(5));

        Assert.Equal(TimeSpan.FromMilliseconds(95), DurationCell.GetFullBarDuration(durations));
    }

    [Fact]
    public void GetFullBarDuration_IsZeroWithNothingListed() =>
        Assert.Equal(TimeSpan.Zero, DurationCell.GetFullBarDuration([]));
}

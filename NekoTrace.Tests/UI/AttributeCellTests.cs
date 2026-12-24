namespace NekoTrace.Tests.UI;

using NekoTrace.Web.UI.Pages.Spans;
using System.Text.Json;
using Xunit;

public sealed class AttributeCellTests
{
    [Fact]
    public void CompareTo_OrdersValuesOfDifferentTypes()
    {
        object?[] values =
        [
            "NaN",
            JsonElement.Parse("""["b"]"""),
            1.5,
            null,
            true,
            10L,
            JsonElement.Parse("""["a"]"""),
            2L,
            0.5,
        ];

        var sorted = values
            .Select(value => new AttributeCell() { Value = value })
            .Order()
            .Select(cell => cell.ToString());

        Assert.Equal([null, "0.5", "1.5", "2", "10", """["a"]""", """["b"]""", "NaN", "True"], sorted);
    }
}

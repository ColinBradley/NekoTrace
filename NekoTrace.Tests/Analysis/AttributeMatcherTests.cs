namespace NekoTrace.Tests.Analysis;

using NekoTrace.Tests.TestData;
using NekoTrace.Web.Analysis.Queries;
using System.Globalization;
using Xunit;

public sealed class AttributeMatcherTests
{
    [Fact]
    public void Matches_ReadsNumbersTheSameInEveryCulture()
    {
        var matcher = AttributeMatcher.Parse("ratio=0.5");
        var span = Fake.Span(attributes: new() { ["ratio"] = 0.5 });

        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            Assert.True(matcher.Matches(span));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void Matches_TakesAnyValueOfARepeatedKey()
    {
        var matcher = AttributeMatcher.Parse("status=500;status=404");

        Assert.True(matcher.Matches(Fake.Span(attributes: new() { ["status"] = 500L })));
        Assert.True(matcher.Matches(Fake.Span(attributes: new() { ["status"] = 404L })));
        Assert.False(matcher.Matches(Fake.Span(attributes: new() { ["status"] = 200L })));
    }

    [Fact]
    public void Matches_AllowsAnEqualsSignInTheValue()
    {
        var matcher = AttributeMatcher.Parse("db.statement=a=b");

        Assert.True(matcher.Matches(Fake.Span(attributes: new() { ["db.statement"] = "a=b" })));
    }
}

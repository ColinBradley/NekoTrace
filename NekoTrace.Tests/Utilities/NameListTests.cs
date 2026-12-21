namespace NekoTrace.Tests.Utilities;

using NekoTrace.Web.Utilities;
using Xunit;

public sealed class NameListTests
{
    [Theory]
    [InlineData("GET /health")]
    [InlineData("a|b")]
    [InlineData("|starts and ends|")]
    [InlineData(@"DOMAIN\user")]
    [InlineData(@"ends with \")]
    [InlineData(@"\|")]
    public void Format_IsUndoneByParse(string name)
    {
        // The second name shows up a separator that was read as part of the first.
        var names = NameList.Parse(NameList.Format([name, "other"]));

        Assert.Equal(new HashSet<string>([name, "other"], StringComparer.Ordinal), names);
    }

    [Fact]
    public void Parse_LeavesOutEmptyNames() =>
        Assert.Equal(["a", "b"], NameList.Parse("|a||b|").Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("|")]
    public void Parse_IsEmptyWithoutAnyNames(string? value) =>
        Assert.Empty(NameList.Parse(value));

    [Fact]
    public void Parse_KeepsABackslashThatEscapesNothing() =>
        Assert.Equal([@"DOMAIN\user"], NameList.Parse(@"DOMAIN\user"));
}

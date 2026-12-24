namespace NekoTrace.Tests.Utilities;

using NekoTrace.Web.Utilities;
using System.Collections.Immutable;
using Xunit;

public sealed class ImmutableArraysTests
{
    [Fact]
    public void IsSameArray_IsTrueForACopyOfTheSameValue()
    {
        ImmutableArray<string> array = ["a", "b"];
        var copy = array;

        Assert.True(ImmutableArrays.IsSameArray(array, copy));
    }

    [Fact]
    public void IsSameArray_IsFalseForAnotherArrayWithTheSameElements()
    {
        ImmutableArray<string> first = ["a", "b"];
        ImmutableArray<string> second = ["a", "b"];

        Assert.False(ImmutableArrays.IsSameArray(first, second));
    }

    [Fact]
    public void IsSameArray_IsTrueForTwoEmptyArrays()
    {
        ImmutableArray<string> first = [];
        ImmutableArray<string> second = [];

        Assert.True(ImmutableArrays.IsSameArray(first, second));
    }
}

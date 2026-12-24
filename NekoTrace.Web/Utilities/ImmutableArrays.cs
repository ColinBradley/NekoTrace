namespace NekoTrace.Web.Utilities;

using System.Collections.Immutable;
using System.Runtime.InteropServices;

internal static class ImmutableArrays
{
    /// <summary>
    /// Whether both values wrap the same underlying array. The elements aren't compared.
    /// </summary>
    public static bool IsSameArray<T>(ImmutableArray<T> first, ImmutableArray<T> second) =>
        object.ReferenceEquals(
            ImmutableCollectionsMarshal.AsArray(first),
            ImmutableCollectionsMarshal.AsArray(second)
        );
}

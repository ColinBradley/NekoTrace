namespace NekoTrace.Web.Analysis.Formatting;

/// <summary>
/// Fits a value that may be many lines long onto one line of output.
/// Line breaks become <c>⏎</c> and tabs become spaces before the value is truncated.
/// </summary>
/// <remarks>
/// In <see cref="TextFormatter"/>'s tree, a multi-line value such as <c>error.stack</c> would break the indentation
/// that shows the tree's structure.
/// In <see cref="FlatFormatter"/>, a newline would split one span across two lines.
/// A tab there would shift every later field into the wrong column.
/// </remarks>
internal static class Inline
{
    private const string BREAK = " ⏎ ";

    public static string? Value(string? value, int length)
    {
        if (value is null)
        {
            return null;
        }

        var folded = value.ReplaceLineEndings(BREAK).Replace('\t', ' ');

        return folded.Length <= length ? folded : folded[..length] + "…";
    }
}

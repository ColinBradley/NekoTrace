namespace NekoTrace.Web.Utilities;

using System.Collections.Immutable;
using System.Text;

/// <summary>
/// The format of a list of names in a query parameter, which is <c>one|two</c>.
/// A <c>|</c> or <c>\</c> inside a name has a <c>\</c> before it.
/// </summary>
internal static class NameList
{
    private const char SEPARATOR = '|';
    private const char ESCAPE = '\\';

    /// <summary>
    /// Reads a list, leaving out empty names.
    /// A <c>\</c> before any other character is kept as part of the name.
    /// </summary>
    public static ImmutableHashSet<string> Parse(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }

        var names = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var name = new StringBuilder();

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];

            if (character is SEPARATOR)
            {
                AddName();
                continue;
            }

            if (character is ESCAPE && index + 1 < value.Length && value[index + 1] is SEPARATOR or ESCAPE)
            {
                index++;
                character = value[index];
            }

            name.Append(character);
        }

        AddName();

        return names.ToImmutable();

        void AddName()
        {
            if (name.Length > 0)
            {
                names.Add(name.ToString());
                name.Clear();
            }
        }
    }

    public static string Format(IEnumerable<string> names) =>
        string.Join(
            SEPARATOR,
            names.Select(
                n => n
                    .Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("|", "\\|", StringComparison.Ordinal)
            )
        );
}

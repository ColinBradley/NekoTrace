namespace NekoTrace.Cli;

using System.Globalization;
using System.Text;

/// <summary>
/// Builds the query string for one request, including its leading <c>?</c>.
/// </summary>
/// <remarks>
/// Every <c>Add</c> skips a null or empty value,
/// so an option the user leaves out is not sent and the server's default applies.
/// Don't send a default from the CLI, because the <c>--help</c> descriptions state the server's defaults,
/// and a second set of defaults would drift from them.
/// Values are formatted with the invariant culture, so a query string means the same on every machine.
/// </remarks>
internal sealed class Query
{
    private readonly StringBuilder mQuery = new();

    public Query Add(string key, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return this;
        }

        mQuery.Append(mQuery.Length is 0 ? '?' : '&')
            .Append(Uri.EscapeDataString(key))
            .Append('=')
            .Append(Uri.EscapeDataString(value));

        return this;
    }

    public Query Add(string key, bool? value) =>
        value is null ? this : this.Add(key, value.Value ? "true" : "false");

    public Query Add(string key, int? value) =>
        this.Add(key, value?.ToString(CultureInfo.InvariantCulture));

    public Query Add(string key, double? value) =>
        this.Add(key, value?.ToString("R", CultureInfo.InvariantCulture));

    public override string ToString() => mQuery.ToString();
}

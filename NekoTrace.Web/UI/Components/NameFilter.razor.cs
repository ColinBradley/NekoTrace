namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using NekoTrace.Web.Utilities;
using System.Collections.Immutable;

/// <summary>
/// Chooses which names a list shows, from inside the options of a grid column.
/// The choice is kept in one of two query parameters: the names to hide, or the only names to show.
/// </summary>
public sealed partial class NameFilter
{
    [Parameter, EditorRequired]
    public required IEnumerable<(string Name, int Count)> Names { get; set; }

    [Parameter, EditorRequired]
    public required string IgnoredNamesParameter { get; set; }

    [Parameter, EditorRequired]
    public required ImmutableHashSet<string> IgnoredNames { get; set; }

    [Parameter, EditorRequired]
    public required string ExclusiveNamesParameter { get; set; }

    /// <summary>
    /// The only names to show, or null to show every name that isn't ignored.
    /// </summary>
    [Parameter, EditorRequired]
    public required ImmutableHashSet<string>? ExclusiveNames { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    private string FilterText { get; set; } = string.Empty;

    private bool IsIncluded(string name) =>
        this.ExclusiveNames?.Contains(name) ?? !this.IgnoredNames.Contains(name);

    private bool MatchesFilter(string name) =>
        name.Contains(this.FilterText.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private string GetToggleUri(string name)
    {
        var (parameter, names) = this.ExclusiveNames is null
            ? (this.IgnoredNamesParameter, this.IgnoredNames)
            : (this.ExclusiveNamesParameter, this.ExclusiveNames);

        var newNames = names.Remove(name);
        if (newNames.Count == names.Count)
        {
            newNames = names.Add(name);
        }

        return this.Navigation.GetUriWithQueryParameter(
            parameter,
            newNames.IsEmpty ? null : NameList.Format(newNames)
        );
    }

    private string GetShowOnlyUri(string name) =>
        this.Navigation.GetUriWithQueryParameters(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [this.IgnoredNamesParameter] = null,
                [this.ExclusiveNamesParameter] = NameList.Format([name]),
            }
        );
}

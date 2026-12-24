namespace NekoTrace.Web.UI.Pages.Spans;

using System.Collections.Immutable;
using System.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using NekoTrace.Web.Analysis.Queries;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Utilities;

public sealed partial class SpansPage : IDisposable
{
    private ImmutableHashSet<string> mIgnoredSpanNamesSet = [];
    private string? mIgnoredSpanNamesRaw;

    private ImmutableHashSet<string> mExclusiveSpanNamesSet = [];
    private string? mExclusiveSpanNamesRaw;

    private AttributeMatcher mSpanAttributeFilter = AttributeMatcher.Empty;
    private string? mSpanAttributeFilterRaw;

    private bool mHasPendingRefresh;

    [Inject]
    public required TracesRepository TracesRepo { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    [SupplyParameterFromQuery]
    private double? DurationMinimum { get; set; }

    [SupplyParameterFromQuery]
    private double? DurationMaximum { get; set; }

    [SupplyParameterFromQuery]
    private bool? HasError { get; set; }

    [SupplyParameterFromQuery]
    private bool? RootSpansOnly { get; set; }

    [SupplyParameterFromQuery]
    private string? IgnoredSpanNames { get; set; }

    [SupplyParameterFromQuery]
    private string? ExclusiveSpanNames { get; set; }

    [SupplyParameterFromQuery]
    private string? SpanAttributeFilter { get; set; }

    private ImmutableHashSet<string> IgnoredSpanNamesSet
    {
        get
        {
            if (
                !string.Equals(
                    this.IgnoredSpanNames,
                    mIgnoredSpanNamesRaw,
                    StringComparison.Ordinal
                )
            )
            {
                mIgnoredSpanNamesSet = NameList.Parse(this.IgnoredSpanNames);
                mIgnoredSpanNamesRaw = this.IgnoredSpanNames;
            }

            return mIgnoredSpanNamesSet;
        }
    }

    private ImmutableHashSet<string> ExclusiveSpanNamesSet
    {
        get
        {
            if (
                !string.Equals(
                    this.ExclusiveSpanNames,
                    mExclusiveSpanNamesRaw,
                    StringComparison.Ordinal
                )
            )
            {
                mExclusiveSpanNamesSet = NameList.Parse(this.ExclusiveSpanNames);
                mExclusiveSpanNamesRaw = this.ExclusiveSpanNames;
            }

            return mExclusiveSpanNamesSet;
        }
    }

    private GridSort<SpanRepository> SpanErrorGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.ErrorSpans.Count);

    private GridSort<SpanRepository> SpanNameGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.Name);

    private GridSort<SpanRepository> AverageDurationGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.AverageDuration);

    private GridSort<SpanRepository> LibraryNameGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => string.Join(", ", s.LibraryNames));

    private GridSort<SpanRepository> TotalDurationGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.Durations.TotalMs);

    private GridSort<SpanRepository> P95DurationGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.Durations.P95Ms);

    /// <summary>
    /// Orders names by how many times longer their slowest span is than their median span.
    /// </summary>
    private GridSort<SpanRepository> TailRatioGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.Durations.TailRatio);

    private GridSort<SpanRepository> MinDurationGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.MinDuration);

    private GridSort<SpanRepository> MaxDurationGridSort { get; } =
        GridSort<SpanRepository>.ByAscending(s => s.MaxDuration);

    /// <summary>
    /// The filters that would otherwise only be visible by opening a column's options.
    /// </summary>
    private IEnumerable<(string Text, string ClearHref)> ActiveFilters
    {
        get
        {
            if (this.ExclusiveSpanNamesSet.Count > 0)
            {
                yield return (
                    this.ExclusiveSpanNamesSet.Count is 1
                        ? this.ExclusiveSpanNamesSet.Single()
                        : $"{this.ExclusiveSpanNamesSet.Count} names",
                    this.GetUriWithout(nameof(this.ExclusiveSpanNames))
                );
            }
            else if (this.IgnoredSpanNamesSet.Count > 0)
            {
                yield return (
                    this.IgnoredSpanNamesSet.Count is 1
                        ? $"Not {this.IgnoredSpanNamesSet.Single()}"
                        : $"{this.IgnoredSpanNamesSet.Count} names hidden",
                    this.GetUriWithout(nameof(this.IgnoredSpanNames))
                );
            }

            if (this.HasError is bool hasError)
            {
                yield return (hasError ? "With errors" : "Without errors", this.GetUriWithout(nameof(this.HasError)));
            }

            if (this.DurationMinimum is double durationMinimum)
            {
                yield return (
                    $"Average ≥ {Durations.FormatSeconds(durationMinimum)}",
                    this.GetUriWithout(nameof(this.DurationMinimum))
                );
            }

            if (this.DurationMaximum is double durationMaximum)
            {
                yield return (
                    $"Average ≤ {Durations.FormatSeconds(durationMaximum)}",
                    this.GetUriWithout(nameof(this.DurationMaximum))
                );
            }
        }
    }

    private AttributeMatcher ParsedSpanAttributeFilter
    {
        get
        {
            if (!string.Equals(this.SpanAttributeFilter, mSpanAttributeFilterRaw, StringComparison.Ordinal))
            {
                mSpanAttributeFilter = AttributeMatcher.Parse(this.SpanAttributeFilter);
                mSpanAttributeFilterRaw = this.SpanAttributeFilter;
            }

            return mSpanAttributeFilter;
        }
    }

    private IEnumerable<(string Name, int Count)> SpanNamesWithCounts =>
        this.TracesRepo.SpanRepositoriesByName.Values
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .Select(r => (r.Name, r.Spans.Count));

    private IQueryable<SpanRepository> FilteredSpans =>
        this.TracesRepo.SpanRepositoriesByName.Values
            .AsQueryable()
            .Where(s => this.RootSpansOnly == null || !this.RootSpansOnly.Value || s.IsRootSpan)
            .Where(s => (this.DurationMinimum ?? 0) <= s.AverageDuration.TotalSeconds)
            .Where(s => (this.DurationMaximum ?? double.MaxValue) >= s.AverageDuration.TotalSeconds)
            .Where(s => this.HasError == null || this.HasError.Value == (s.ErrorSpans.Count > 0))
            .Where(s => !this.IgnoredSpanNamesSet.Contains(s.Name))
            .Where(s =>
                this.ExclusiveSpanNamesSet.IsEmpty
                || this.ExclusiveSpanNamesSet.Contains(s.Name)
            )
            .Where(s =>
                this.ParsedSpanAttributeFilter.IsEmpty
                || s.Spans.Any(this.ParsedSpanAttributeFilter.Matches)
            );

    protected override void OnInitialized()
    {
        base.OnInitialized();

        this.TracesRepo.TracesChanged += this.TracesRepo_TracesChanged;
    }

    private async void TracesRepo_TracesChanged()
    {
        if (!Interlocked.Exchange(ref mHasPendingRefresh, true))
        {
            await this.InvokeForViewerAsync(this.StateHasChanged);

            await Task.Delay(REFRESH_INTERVAL_MS);

            await this.InvokeForViewerAsync(this.StateHasChanged);
            Interlocked.Exchange(ref mHasPendingRefresh, false);
        }
    }

    private void DurationMinimum_Change(ChangeEventArgs e)
    {
        this.DurationMinimum = InputValues.TryParseDouble(e.Value) is double value and > 0 ? value : null;

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(
                nameof(this.DurationMinimum),
                this.DurationMinimum
            ),
            replace: true
        );
    }

    private void DurationMaximum_Change(ChangeEventArgs e)
    {
        this.DurationMaximum = InputValues.TryParseDouble(e.Value) is double value and > 0 ? value : null;

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(
                nameof(this.DurationMaximum),
                this.DurationMaximum
            ),
            replace: true
        );
    }

    private void ToggleHasError(bool value)
    {
        this.HasError = (this.HasError, value) switch
        {
            (null, false) => false,
            (null, true) => true,
            (false, false) => null,
            (false, true) => true,
            (true, false) => false,
            (true, true) => null,
        };

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.HasError), this.HasError),
            replace: true
        );
    }

    private void RootSpansOnly_Change(ChangeEventArgs e)
    {
        var newValue = e.Value as bool? ?? false;

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.RootSpansOnly), newValue ? newValue : null),
            replace: true
        );
    }

    private void SpanAttributeFilter_Change(ChangeEventArgs e)
    {
        var newValue = e.Value as string;
        if (string.IsNullOrWhiteSpace(newValue))
        {
            newValue = null;
        }

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.SpanAttributeFilter), newValue),
            replace: true
        );
    }

    private string GetUriWithout(string queryParameterName) =>
        this.Navigation.GetUriWithQueryParameter(queryParameterName, (string?)null);

    public void Dispose()
    {
        this.TracesRepo.TracesChanged -= this.TracesRepo_TracesChanged;
    }
}

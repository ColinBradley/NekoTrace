namespace NekoTrace.Web.UI.Pages.Spans;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using NekoTrace.Web.UI.Components;
using NekoTrace.Web.Utilities;
using System.Collections.Immutable;
using System.Linq;

public sealed partial class SpanPage : IDisposable
{
    private ImmutableDictionary<string, string> mSpanAttributeFilter = ImmutableDictionary<
        string,
        string
    >.Empty;
    private string? mSpanAttributeFilterRaw;

    private DateTimeOffset? mStartTime;
    private string? mStartTimeRaw;

    private DateTimeOffset? mEndTime;
    private string? mEndTimeRaw;

    // The parsed times depend on the browser's zone as well as the text, so the cached pair has to be thrown
    // away when the zone arrives rather than only when the text changes.
    private string? mParsedTimesTimeZoneId;

    private bool mHasPendingRefresh;

    [Inject]
    public required TracesRepository TracesRepo { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    [Inject]
    public required BrowserTimeZone BrowserTimeZone { get; set; }

    [Parameter]
    public required string SpanName { get; set; }

    [SupplyParameterFromQuery]
    public string? TraceId { get; set; }

    [SupplyParameterFromQuery(Name = TraceViewComponent.SELECTED_SPAN_ID_PARAMETER)]
    private string? SelectedSpanId { get; set; }

    [SupplyParameterFromQuery]
    private double? DurationMinimum { get; set; }

    [SupplyParameterFromQuery]
    private double? DurationMaximum { get; set; }

    [SupplyParameterFromQuery]
    private bool? HasError { get; set; }

    [SupplyParameterFromQuery]
    private string? CustomColumns { get; set; }

    [SupplyParameterFromQuery]
    private string? SpanAttributeFilter { get; set; }

    [SupplyParameterFromQuery]
    private string? StartTime { get; set; }

    [SupplyParameterFromQuery]
    private string? EndTime { get; set; }

    private string? NewColumnValue { get; set; }

    private string[] EffectiveCustomColumns =>
       this.CustomColumns?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? [];

    private string TracesGridStyle =>
        $"grid-template-columns: min-content minmax(15ch, 1fr) min-content minmax(min-content, 9em) {string.Join(' ', this.EffectiveCustomColumns.Select(_ => "min-content"))};";

    private ImmutableDictionary<string, string> ParsedSpanAttributesFilter
    {
        get
        {
            if (
                !string.Equals(
                    this.SpanAttributeFilter,
                    mSpanAttributeFilterRaw,
                    StringComparison.Ordinal
                )
            )
            {
                mSpanAttributeFilter = ImmutableDictionary<string, string>.Empty.AddRange(
                    this.SpanAttributeFilter?.Split(';')
                        .Select<string, KeyValuePair<string, string>?>(f =>
                            f.Split('=', 2) switch
                            {
                                [string k, string v] => new KeyValuePair<string, string>(
                                    k.Trim(),
                                    v.Trim()
                                ),
                                _ => null,
                            }
                        )
                        .Where(p => p is not null)
                        .Select(p => p!.Value)
                        .DistinctBy(p => p.Key)
                        ?? []
                );

                mSpanAttributeFilterRaw = this.SpanAttributeFilter;
            }

            return mSpanAttributeFilter;
        }
    }

    private DateTimeOffset? EffectiveStartTime
    {
        get
        {
            this.EnsureParsedTimes();

            return mStartTime;
        }
    }

    private DateTimeOffset? EffectiveEndTime
    {
        get
        {
            this.EnsureParsedTimes();

            return mEndTime;
        }
    }

    /// <summary>
    /// Reparses the start and end filter text when either it or the browser's zone — which the text is read in,
    /// since a datetime-local input carries no offset of its own — has changed. Both are done together so that
    /// one noticing the new zone doesn't leave the other holding a value parsed against the old one.
    /// </summary>
    private void EnsureParsedTimes()
    {
        if (
            string.Equals(this.StartTime, mStartTimeRaw, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.EndTime, mEndTimeRaw, StringComparison.OrdinalIgnoreCase)
            && string.Equals(this.BrowserTimeZone.Id, mParsedTimesTimeZoneId, StringComparison.Ordinal)
        )
        {
            return;
        }

        mStartTime = this.BrowserTimeZone.ParseInputToLocal(this.StartTime);
        mStartTimeRaw = this.StartTime;

        mEndTime = this.BrowserTimeZone.ParseInputToLocal(this.EndTime);
        mEndTimeRaw = this.EndTime;

        mParsedTimesTimeZoneId = this.BrowserTimeZone.Id;
    }

    private GridSort<SpanData> TraceStartGridSort { get; } = GridSort<SpanData>.ByAscending(t => t.StartTime);

    private GridSort<SpanData> SpanHasErrorGridSort { get; } =
        GridSort<SpanData>.ByAscending(t => t.StatusCode == OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error);

    private GridSort<SpanData> DurationGridSort { get; } =
        GridSort<SpanData>.ByAscending(s => s.Duration);

    /// <summary>
    /// The filters that would otherwise only be visible by opening a column's options.
    /// </summary>
    private IEnumerable<(string Text, string ClearHref)> ActiveFilters
    {
        get
        {
            if (this.HasError is bool hasError)
            {
                yield return (hasError ? "With errors" : "Without errors", this.GetUriWithout(nameof(this.HasError)));
            }

            if (this.DurationMinimum is double durationMinimum)
            {
                yield return (
                    $"≥ {Durations.Format(TimeSpan.FromSeconds(durationMinimum))}",
                    this.GetUriWithout(nameof(this.DurationMinimum))
                );
            }

            if (this.DurationMaximum is double durationMaximum)
            {
                yield return (
                    $"≤ {Durations.Format(TimeSpan.FromSeconds(durationMaximum))}",
                    this.GetUriWithout(nameof(this.DurationMaximum))
                );
            }

            if (this.EffectiveStartTime is DateTimeOffset startTime)
            {
                yield return ($"From {startTime:g}", this.GetUriWithout(nameof(this.StartTime)));
            }

            if (this.EffectiveEndTime is DateTimeOffset endTime)
            {
                yield return ($"Until {endTime:g}", this.GetUriWithout(nameof(this.EndTime)));
            }
        }
    }

    private string GetUriWithout(string queryParameterName) =>
        this.Navigation.GetUriWithQueryParameter(queryParameterName, (string?)null);

    private ImmutableList<SpanData> Spans =>
        this.TracesRepo.SpanRepositoriesByName.TryGetValue(this.SpanName, out var spanRepository)
            ? spanRepository.Spans
            : [];

    private IQueryable<SpanData> FilteredSpans =>
        this.Spans
            .Where(s => (this.DurationMinimum ?? 0) <= s.Duration.TotalSeconds)
            .Where(s => (this.DurationMaximum ?? double.MaxValue) >= s.Duration.TotalSeconds)
            .Where(s => this.HasError == null || (s.StatusCode == OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error == this.HasError))
            .Where(s => this.EffectiveStartTime == null || this.EffectiveStartTime < s.StartTime)
            .Where(s => this.EffectiveEndTime == null || this.EffectiveEndTime > s.StartTime)
            .Where(this.SpanPassesFilter)
            .AsQueryable();

    private IEnumerable<string> SpanAttributeKeys =>
        this.Spans
            .SelectMany(s => s.Attributes.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    protected override void OnInitialized()
    {
        base.OnInitialized();

        this.TracesRepo.TracesChanged += this.TracesRepo_TracesChanged;
        this.BrowserTimeZone.Changed += this.StateHasChanged;
    }

    private async void TracesRepo_TracesChanged()
    {
        if (!Interlocked.Exchange(ref mHasPendingRefresh, true))
        {
            await this.InvokeAsync(this.StateHasChanged);

            await Task.Delay(500);

            await this.InvokeAsync(this.StateHasChanged);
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

    private void StartTime_Input(ChangeEventArgs e)
    {
        var newValue = e.Value as string;
        if (string.IsNullOrWhiteSpace(newValue))
        {
            newValue = null;
        }

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.StartTime), newValue),
            replace: true
        );
    }

    private void EndTime_Input(ChangeEventArgs e)
    {
        var newValue = e.Value as string;
        if (string.IsNullOrWhiteSpace(newValue))
        {
            newValue = null;
        }

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.EndTime), newValue),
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

    private void AddColumnForm_Submit()
    {
        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(
                nameof(this.CustomColumns),
                string.Join(';', this.EffectiveCustomColumns.Concat([this.NewColumnValue]))
            ),
            replace: true
        );

        this.NewColumnValue = null;
    }

    private void RemoveColumnButton_Click(string columnName)
    {
        var newValue = string.Join(
            ';',
            this.EffectiveCustomColumns.Where(c =>
                !string.Equals(c, columnName, StringComparison.Ordinal)
            )
        );

        if (newValue.Length is 0)
        {
            newValue = null;
        }

        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(nameof(this.CustomColumns), newValue),
            replace: true
        );
    }

    private bool SpanPassesFilter(SpanData span)
    {
        var parsedSpanAttributesFilter = this.ParsedSpanAttributesFilter;
        if (parsedSpanAttributesFilter.Count is 0)
        {
            return true;
        }

        return parsedSpanAttributesFilter.Any(filterPair =>
            span.Attributes.TryGetValue(filterPair.Key, out var spanAttributeValue)
            && string.Equals(
                filterPair.Value,
                spanAttributeValue?.ToString(),
                StringComparison.OrdinalIgnoreCase
            )
        );
    }

    public void Dispose()
    {
        this.TracesRepo.TracesChanged -= this.TracesRepo_TracesChanged;
        this.BrowserTimeZone.Changed -= this.StateHasChanged;
    }
}

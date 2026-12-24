namespace NekoTrace.Web.UI.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Microsoft.JSInterop;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Services;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

public sealed partial class TraceViewComponent : IDisposable
{
    public const string SELECTED_SPAN_ID_PARAMETER = "selectedSpanId";

    private static readonly ImmutableArray<string> sTraceViewOptionParameters =
    [
        "groupSpans",
        "adjustClockSkew",
        "highlightSelfTime",
        "showMinimap",
        "SpanColorSelector",
        "expandSpanValues",
        SELECTED_SPAN_ID_PARAMETER,
        "hiddenSpanNames",
        "hiddenSpanIds",
        "hiddenAttributeNames",
    ];

    /// <summary>
    /// The trace that the last render showed, or null when there was no trace to show.
    /// </summary>
    private TraceItem? mRenderedTrace;

    /// <summary>
    /// The spans that the trace had at the last render.
    /// They are kept separately because <see cref="TraceItem.Spans"/> changes when spans arrive.
    /// </summary>
    private ImmutableArray<SpanData> mRenderedSpans;

    /// <summary>
    /// The spans last sent to the trace viewer. Empty when the page has no viewer.
    /// </summary>
    private ImmutableArray<SpanData> mClientSpans;
    private DotNetObjectReference<TraceViewComponent>? mSelfReference;
    private bool mHasPendingRefresh;

    [Parameter, EditorRequired]
    public required string TraceId { get; set; }

    [Parameter]
    public bool IsSmallMode { get; set; }

    [Inject]
    public required TracesRepository TracesRepo { get; set; }

    [Inject]
    public required BrowserTimeZone BrowserTimeZone { get; set; }

    [Inject]
    public required IJSRuntime JSRuntime { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    private ElementReference? TraceViewElement { get; set; }

    private IJSObjectReference? TraceModule { get; set; }

    private TraceItem? Trace =>
        this.TraceId is null
            ? null
            : this.TracesRepo.TryGetTrace(this.TraceId);

    /// <summary>
    /// Whether the trace has gained spans, or been removed, since the last render.
    /// </summary>
    private bool HasTraceChanged =>
        !IsSameArray(mRenderedSpans, this.Trace?.Spans ?? []);

    private string FullViewUri =>
        QueryHelpers.AddQueryString(
            $"traces/{Uri.EscapeDataString(this.TraceId)}",
            this.GetCurrentOptions()
        );

    /// <summary>
    /// The URL of a linked span's trace, with the current view options except for the selected span.
    /// The viewer replaces {traceId} with the linked trace's id.
    /// </summary>
    private string LinkedTraceHrefTemplate =>
        QueryHelpers.AddQueryString(
            "/traces/{traceId}",
            this.GetCurrentOptions().Where(option => option.Key is not SELECTED_SPAN_ID_PARAMETER)
        );

    protected override void OnInitialized()
    {
        base.OnInitialized();

        this.TracesRepo.TracesChanged += this.TracesRepo_TracesChanged;
        this.Navigation.LocationChanged += this.Navigation_LocationChanged;
        this.BrowserTimeZone.Changed += this.StateHasChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            this.TraceModule = await this.JSRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                "/js/traceViewInterop.js"
            );

            mSelfReference = DotNetObjectReference.Create(this);
        }

        // Uses what the last render saved, because the repository can have changed since then.
        // A null trace means that the last render put no viewer on the page.
        var trace = mRenderedTrace;
        if (
            this.TraceModule is null
            || trace is null
            || this.TraceViewElement is null
            || IsSameArray(mClientSpans, mRenderedSpans)
        )
        {
            return;
        }

        mClientSpans = mRenderedSpans;

        await this.TraceModule.InvokeVoidAsync(
            "initialize",
            this.TraceViewElement,
            new TraceViewData()
            {
                TraceId = trace.Id,

                // Use a slim version of spans to reduce the amount of data sent to the browser.
                // But also because parsing JSON is "slow".
                Spans = mClientSpans.Select(
                    s =>
                    new SpanDataSlim()
                    {
                        Id = s.Id,
                        ParentSpanId = s.ParentSpanId,
                        Name = s.Name,
                        Kind = s.Kind,
                        Attributes = s.Attributes,
                        StartTimeMs = s.StartTimeMs,
                        EndTimeMs = s.EndTimeMs,
                        StatusCode = s.StatusCode,
                        StatusMessage = s.StatusMessage,
                        Events = s.Events,
                        Links = s.Links,
                    }
                ),
                MaxSpanDurationMsByName = this.GetSpanNameMaxDurations(mRenderedSpans),
            },
            mSelfReference,
            nameof(this.Navigate)
        );
    }

    /// <summary>
    /// Called after the view has changed the URL, so <see cref="NavigationManager"/> does not go stale.
    /// </summary>
    [JSInvokable]
    // JS interop hands over a string and NavigateTo takes one, so a Uri would only be a parse and back.
#pragma warning disable CA1054 // URI-like parameters should not be strings
    public void Navigate(string url)
#pragma warning restore CA1054
    {
        this.Navigation.NavigateTo(url, replace: true);
    }

    private async void TracesRepo_TracesChanged()
    {
        // The event is raised for a change to any trace, so changes to other traces are ignored here.
        if (!this.HasTraceChanged || Interlocked.Exchange(ref mHasPendingRefresh, true))
        {
            return;
        }

        await this.InvokeForViewerAsync(this.StateHasChanged);

        await Task.Delay(500);

        // The flag is cleared before the check.
        // Otherwise, a change that arrives between the check and the clearing would be missed.
        Interlocked.Exchange(ref mHasPendingRefresh, false);

        if (this.HasTraceChanged)
        {
            await this.InvokeForViewerAsync(this.StateHasChanged);
        }
    }

    private void Navigation_LocationChanged(object? sender, LocationChangedEventArgs e)
    {
        // Ensure FullViewUri and LinkedTraceHrefTemplate are fresh
        _ = this.InvokeAsync(this.StateHasChanged);
    }

    private void RemoveButton_Click()
    {
        if (this.Trace is null)
        {
            return;
        }

        this.TracesRepo.RemoveTrace(this.Trace);
    }

    /// <summary>
    /// Saves the trace and its current spans for <see cref="OnAfterRenderAsync"/> and
    /// <see cref="HasTraceChanged"/>, and returns the trace.
    /// Returns null when there is no trace to show.
    /// Call this once, at the start of each render.
    /// </summary>
    private TraceItem? SnapshotTrace()
    {
        mRenderedTrace = this.Trace;
        mRenderedSpans = mRenderedTrace?.Spans ?? [];

        if (mRenderedTrace is null)
        {
            // This render removes the viewer, and a later viewer starts without spans.
            mClientSpans = [];
        }

        return mRenderedTrace;
    }

    /// <summary>The trace view options in the current URL.</summary>
    private IEnumerable<KeyValuePair<string, StringValues>> GetCurrentOptions()
    {
        var query = QueryHelpers.ParseQuery(new Uri(this.Navigation.Uri).Query);

        return sTraceViewOptionParameters
            .Where(query.ContainsKey)
            .Select(name => new KeyValuePair<string, StringValues>(name, query[name]));
    }

    private Dictionary<string, double> GetSpanNameMaxDurations(ImmutableArray<SpanData> spans)
    {
        var maxDurations = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var name in spans.Select(s => s.Name).Distinct(StringComparer.Ordinal))
        {
            if (this.TracesRepo.SpanRepositoriesByName.TryGetValue(name, out var spanRepository))
            {
                maxDurations[name] = spanRepository.MaxDuration.TotalMilliseconds;
            }
        }

        return maxDurations;
    }

    private static bool IsSameArray(ImmutableArray<SpanData> first, ImmutableArray<SpanData> second) =>
        object.ReferenceEquals(
            ImmutableCollectionsMarshal.AsArray(first),
            ImmutableCollectionsMarshal.AsArray(second)
        );

    public void Dispose()
    {
        this.TracesRepo.TracesChanged -= this.TracesRepo_TracesChanged;
        this.Navigation.LocationChanged -= this.Navigation_LocationChanged;
        this.BrowserTimeZone.Changed -= this.StateHasChanged;

        mSelfReference?.Dispose();
    }
}

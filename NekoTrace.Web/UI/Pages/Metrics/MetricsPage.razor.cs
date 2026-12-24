namespace NekoTrace.Web.UI.Pages.Metrics;

using ApexCharts;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using NekoTrace.Web.Repositories.Metrics;
using NekoTrace.Web.Services;
using OpenTelemetry.Proto.Metrics.V1;
using System.Linq;

public sealed partial class MetricsPage : IDisposable
{
    // The colours of a chart's series, in order.
    // The trace viewer's span colours don't suit lines and bars, because they contrast too little with the page.
    private static readonly List<string> sDarkSeriesColors =
        ["#338CED", "#E76624", "#00A888", "#D28E05", "#E24D8B", "#0AAC23", "#9887EF", "#EB6263"];
    private static readonly List<string> sLightSeriesColors =
        ["#257DE0", "#F47230", "#00B894", "#F2A600", "#EE7FAC", "#008A17", "#6A4CE2", "#EC4647"];

    private bool mHasPendingRender;

    private MetricItemBase? mPreviouslySelectedMetric;

    private ApexChart<NumberDataPoint>? mLastRenderedMetricChart;
    private ApexChart<HistogramItem>? mLastRenderedHistogramChart;

    public MetricsPage()
    {
        this.HistogramChartOptions.Theme = this.MetricChartOptions.Theme = new Theme()
        {
            Mode = Mode.Dark,
        };
        this.HistogramChartOptions.Chart.Background = this.MetricChartOptions.Chart.Background = "transparent";
        this.HistogramChartOptions.Chart.FontFamily = this.MetricChartOptions.Chart.FontFamily = "inherit";
        this.HistogramChartOptions.Chart.Animations = this.MetricChartOptions.Chart.Animations = new Animations()
        {
            Enabled = false,
        };
        this.HistogramChartOptions.Xaxis = new XAxis()
        {
            Type = XAxisType.Category,
        };
        this.MetricChartOptions.Xaxis = new XAxis()
        {
            Type = XAxisType.Datetime,
            Labels = new XAxisLabels()
            {
                // The points go over as UTC instants; false lets ApexCharts label them in the browser's own zone,
                // which is where every other timestamp in the UI is shown.
                DatetimeUTC = false,
            },
        };
        this.MetricChartOptions.Stroke = new Stroke()
        {
            Curve = Curve.Straight,
            Width = 2,
        };
        this.MetricChartOptions.Tooltip = new Tooltip()
        {
            X = new TooltipX()
            {
                Format = "HH:mm:ss",
                Show = false,
            }
        };
        this.HistogramChartOptions.Grid = this.MetricChartOptions.Grid = new Grid();
    }

    [Inject]
    public required BrowserTheme BrowserTheme { get; set; }

    [Inject]
    public required MetricsRepository MetricsRepo { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    [SupplyParameterFromQuery]
    public string? MetricName { get; set; }

    [SupplyParameterFromQuery]
    public string? ResourceKey { get; set; }

    [SupplyParameterFromQuery]
    public bool? ShowResource { get; set; }

    [SupplyParameterFromQuery]
    public bool? ShowScopeName { get; set; }

    private ApexChart<NumberDataPoint>? MetricChart { get; set; }

    private ApexChart<HistogramItem>? HistogramChart { get; set; }

    private MetricItemBase? SelectedMetric =>
        this.Metrics.FirstOrDefault(m =>
            string.Equals(m.Name, this.MetricName, StringComparison.OrdinalIgnoreCase)
            && (
                // An empty key is not a missing one: it belongs to the resource that has no attributes.
                this.ResourceKey == null
                || string.Equals(m.Resource.Key.Value, this.ResourceKey, StringComparison.OrdinalIgnoreCase)
            )
        );

    private IQueryable<MetricItemBase> Metrics =>
        this.MetricsRepo.Sums
            .Cast<MetricItemBase>()
            .Concat(this.MetricsRepo.Gauges)
            .Concat(this.MetricsRepo.Histograms)
            .AsQueryable();

    private GridSort<MetricItemBase> MetricNameGridSort { get; } =
        GridSort<MetricItemBase>.ByAscending(i => i.Name);

    private ApexChartOptions<NumberDataPoint> MetricChartOptions { get; } = new();

    private ApexChartOptions<HistogramItem> HistogramChartOptions { get; } = new();

    private string MetricsGridStyle =>
        $"grid-template-columns: max-content max-content {(this.ShowScopeName is true ? "max-content " : "")}{(this.ShowResource is true ? "max-content " : "")}minmax(15ch, 1fr);";

    protected override void OnInitialized()
    {
        base.OnInitialized();

        this.ApplyTheme();

        this.BrowserTheme.Changed += this.BrowserTheme_Changed;
        this.MetricsRepo.Updated += this.Refresh;
    }

    protected override void OnAfterRender(bool firstRender)
    {
        base.OnAfterRender(firstRender);

        mPreviouslySelectedMetric?.Updated -= this.Refresh;

        mPreviouslySelectedMetric = this.SelectedMetric;

        mPreviouslySelectedMetric?.Updated += this.Refresh;

        if (mHasPendingRender)
        {
            if (this.MetricChart is not null && this.MetricChart == mLastRenderedMetricChart)
            {
                this.MetricChart.RenderAsync();
            }

            if (this.HistogramChart is not null && this.HistogramChart == mLastRenderedHistogramChart)
            {
                this.HistogramChart.RenderAsync();
            }

            mHasPendingRender = false;
        }

        mLastRenderedMetricChart = this.MetricChart;
        mLastRenderedHistogramChart = this.HistogramChart;
    }

    private void Refresh()
    {
        _ = this.InvokeForViewerAsync(
            () =>
            {
                // We might still be waiting on the component to render,
                // so flag to do this again after a render.
                mHasPendingRender = true;

                this.StateHasChanged();
            }
        );
    }

    private void ApplyTheme()
    {
        // Both sets of chart options share one Theme and one Grid, so these changes reach both charts.
        this.MetricChartOptions.Theme.Mode = this.BrowserTheme.IsDark ? Mode.Dark : Mode.Light;
        this.MetricChartOptions.Grid.BorderColor = this.BrowserTheme.IsDark ? "#2B3037" : "#DFE3E8";

        this.HistogramChartOptions.Chart.ForeColor = this.MetricChartOptions.Chart.ForeColor =
            this.BrowserTheme.IsDark ? "#98A1AD" : "#5A6370";

        this.HistogramChartOptions.Colors = this.MetricChartOptions.Colors =
            this.BrowserTheme.IsDark ? sDarkSeriesColors : sLightSeriesColors;
    }

    private void BrowserTheme_Changed()
    {
        this.ApplyTheme();
        this.Refresh();
    }

    private async void MetricLink_Click()
    {
        this.Refresh();
    }

    private void ShowResource_Change(ChangeEventArgs e) =>
        this.SetOption(nameof(this.ShowResource), e.Value is true);

    private void ShowScopeName_Change(ChangeEventArgs e) =>
        this.SetOption(nameof(this.ShowScopeName), e.Value is true);

    private void SetOption(string queryParameterName, bool isOn) =>
        this.Navigation.NavigateTo(
            this.Navigation.GetUriWithQueryParameter(queryParameterName, isOn ? true : (bool?)null),
            replace: true
        );

    private static string? GetServiceName(MetricItemBase metric) =>
        metric.Resource.Attributes.GetValueOrDefault("service.name");

    /// <summary>
    /// Gets the latest bucket counts of each of a metric's histograms.
    /// Every series has the same buckets in the same order, because the chart matches them up by position.
    /// Buckets that are empty in every histogram are left out.
    /// </summary>
    private static IEnumerable<(string Name, HistogramItem[] Items)> GetHistogramSeries(MetricHistograms metric)
    {
        (string Name, HistogramItem[] Items)[] series =
        [
            .. metric.Histograms
                .OrderBy(h => h.Key, StringComparer.Ordinal)
                .Select(h => (h.Key is "" ? metric.Name : h.Key, GetHistogramItems(h.Value.MaxBy(d => d.Key).Value))),
        ];

        HistogramItem[] usedBuckets =
        [
            .. series
                .SelectMany(s => s.Items)
                .Where(i => i.Count > 0)
                .DistinctBy(i => i.Label, StringComparer.Ordinal)
                .OrderBy(i => i.UpperBound)
                .ThenBy(i => i.LowerBound),
        ];

        return series.Select(
            s =>
            {
                var countsByLabel = s.Items.ToDictionary(i => i.Label, i => i.Count, StringComparer.Ordinal);

                return (
                    s.Name,
                    usedBuckets
                        .Select(b => b with { Count = countsByLabel.GetValueOrDefault(b.Label) })
                        .ToArray()
                );
            }
        );
    }

    private static HistogramItem[] GetHistogramItems(HistogramDataPoint histogram)
    {
        var bounds = histogram.ExplicitBounds;

        // There is one more bucket than there are bounds. The last one counts everything above the last bound.
        return
        [
            .. histogram.BucketCounts.Select(
                (count, index) =>
                    new HistogramItem()
                    {
                        Count = count,
                        Label =
                            index < bounds.Count
                                ? $"≤ {bounds[index]}"
                                : bounds.Count > 0 ? $"> {bounds[^1]}" : "All",
                        LowerBound = index is 0 ? double.NegativeInfinity : bounds[index - 1],
                        UpperBound = index < bounds.Count ? bounds[index] : double.PositiveInfinity,
                    }
            ),
        ];
    }

    public void Dispose()
    {
        this.BrowserTheme.Changed -= this.BrowserTheme_Changed;
        this.MetricsRepo.Updated -= this.Refresh;
        mPreviouslySelectedMetric?.Updated -= this.Refresh;
    }

    private sealed record HistogramItem
    {
        public required ulong Count { get; init; }

        public required string Label { get; init; }

        public required double LowerBound { get; init; }

        public required double UpperBound { get; init; }
    }
}
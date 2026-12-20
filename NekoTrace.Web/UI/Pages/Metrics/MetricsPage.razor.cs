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
    private bool mHasPendingRender;

    private MetricItemBase? mPreviouslySelectedMetric;

    private ApexChart<NumberDataPoint>? mLastRenderedMetricChart;
    private ApexChart<HistogramItem>? mLastRenderedHistogramChart;

    public MetricsPage()
    {
        this.HistogramChartOptions.Theme = this.MetricChartOptions.Theme = new Theme()
        {
            Mode = Mode.Dark,
            Palette = PaletteType.Palette1,
        };
        //this.MetricChartOptions.Chart.Background = "0000";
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
            Curve = Curve.Smooth,
            Width = 3,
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
                string.IsNullOrEmpty(this.ResourceKey)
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

    protected override void OnInitialized()
    {
        base.OnInitialized();

        this.ApplyTheme();

        this.BrowserTheme.Changed += this.BrowserTheme_Changed;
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
        _ = this.InvokeAsync(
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
        this.MetricChartOptions.Grid.BorderColor = this.BrowserTheme.IsDark ? "#333" : "#DDD";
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

    private void ShowResource_Input(ChangeEventArgs e)
    {
        this.Navigation.NavigateTo(this.Navigation.GetUriWithQueryParameter(nameof(this.ShowResource), (bool)e.Value!));
    }

    private void ShowScopeName_Input(ChangeEventArgs e)
    {
        this.Navigation.NavigateTo(this.Navigation.GetUriWithQueryParameter(nameof(this.ShowScopeName), (bool)e.Value!));
    }

    public void Dispose()
    {
        this.BrowserTheme.Changed -= this.BrowserTheme_Changed;
    }

    private sealed record HistogramItem(ulong Count, double Bound);
}
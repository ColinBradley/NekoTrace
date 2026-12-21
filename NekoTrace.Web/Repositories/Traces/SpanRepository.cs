namespace NekoTrace.Web.Repositories.Traces;

using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Utilities;
using System.Collections.Immutable;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;

public sealed class SpanRepository : IDisposable
{
    private readonly BetterReaderWriterLock mLock = new();
    private TimeSpan? mAverageDuration;
    private SpansSummary? mSummary;

    public string Name { get; private set; } = string.Empty;

    public ImmutableList<SpanData> Spans { get; private set; } = [];

    public ImmutableList<SpanData> ErrorSpans { get; private set; } = [];

    public bool IsRootSpan => this.Spans.Any(s => s.ParentSpanId is null);

    public TimeSpan MinDuration { get; private set; } = TimeSpan.MaxValue;

    public TimeSpan MaxDuration { get; private set; } = TimeSpan.MinValue;

    public TimeSpan AverageDuration
    {
        get
        {
            using var readLock = mLock.UpgradeableRead();

            if (mAverageDuration is null)
            {
                using var writeLock = mLock.Write();

#pragma warning disable CA1508 // Avoid dead conditional code
                if (mAverageDuration is null)
#pragma warning restore CA1508
                {
                    // A repository is normally dropped the moment it empties, but it can be read in the
                    // window before that — and dividing by zero here gives NaN, which FromMilliseconds throws on.
                    mAverageDuration = this.Spans.Count is 0
                        ? TimeSpan.Zero
                        : TimeSpan.FromMilliseconds(
                            this.Spans.Sum(s => s.Duration.TotalMilliseconds)
                            / this.Spans.Count
                        );
                }
            }

            return mAverageDuration.Value;
        }
    }

    internal DurationStatistics Durations => this.GetSummary().Durations;

    /// <summary>
    /// The instrumentation libraries that recorded the spans, in alphabetical order.
    /// </summary>
    internal ImmutableArray<string> LibraryNames => this.GetSummary().LibraryNames;

    internal void AddSpan(SpanData span)
    {
        using var writeLock = mLock.Write();

        this.Spans = this.Spans.Add(span);

        // The cached average is only valid for the set of spans it was computed over.
        mAverageDuration = null;

        if (this.Name is "")
            this.Name = span.Name;

        if (span.StatusCode is StatusCode.Error)
            this.ErrorSpans = this.ErrorSpans.Add(span);

        var duration = span.Duration;
        if (duration < this.MinDuration)
            this.MinDuration = duration;

        if (duration > this.MaxDuration)
            this.MaxDuration = duration;
    }

    internal void RemoveSpan(SpanData span)
    {
        using var writeLock = mLock.Write();

        this.Spans = this.Spans.Remove(span);

        mAverageDuration = null;

        if (span.StatusCode is StatusCode.Error)
            this.ErrorSpans = this.ErrorSpans.Remove(span);

        var duration = span.Duration;
        if (duration == this.MinDuration && this.Spans.Count > 0)
            this.MinDuration = this.Spans.Min(s => s.Duration);

        if (duration == this.MaxDuration && this.Spans.Count > 0)
            this.MaxDuration = this.Spans.Max(s => s.Duration);
    }

    public void Dispose()
    {
        mLock.Dispose();
    }

    /// <summary>
    /// Gets the values that are worked out from all of the spans.
    /// </summary>
    private SpansSummary GetSummary()
    {
        // The summary is kept until the spans change,
        // because the list of span names can be sorted by these values on every render.
        var spans = this.Spans;
        var summary = mSummary;

        if (summary is null || !ReferenceEquals(summary.Spans, spans))
        {
            // Two readers can both get here and do the same work, which is harmless.
            mSummary = summary = new SpansSummary()
            {
                Spans = spans,
                Durations = DurationStatistics.From([.. spans.Select(s => s.Duration.TotalMilliseconds)]),
                LibraryNames =
                [
                    .. spans
                        .Select(s => s.TryGetAttributeValue("otel.library.name") as string)
                        .OfType<string>()
                        .Where(n => n.Length > 0)
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal),
                ],
            };
        }

        return summary;
    }

    private sealed record SpansSummary
    {
        public required ImmutableList<SpanData> Spans { get; init; }

        public required DurationStatistics Durations { get; init; }

        public required ImmutableArray<string> LibraryNames { get; init; }
    }
}

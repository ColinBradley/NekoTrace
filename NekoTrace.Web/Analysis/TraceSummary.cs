namespace NekoTrace.Web.Analysis;

using NekoTrace.Web.Analysis.Queries;
using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;

/// <summary>
/// A fixed size report on one trace, whatever the trace's size.
/// It is the first view a caller should ask for.
/// </summary>
/// <remarks>
/// The summary carries only what is unusual, with no routine spans and no attribute dumps.
/// Its job is to help a reader decide which of the other views to ask for next.
/// </remarks>
internal sealed record TraceSummary
{
    private const string EXCEPTION_EVENT_NAME = "exception";

    public required string TraceId { get; init; }

    public required string? RootSpanName { get; init; }

    public required DateTimeOffset Start { get; init; }

    public required double DurationMs { get; init; }

    public required int SpanCount { get; init; }

    public required int DistinctSpanNames { get; init; }

    public required ImmutableArray<string> Services { get; init; }

    /// <summary>More than one means the trace is a forest — see <see cref="OrphanCount"/>.</summary>
    public required int ForestTopCount { get; init; }

    public required int OrphanCount { get; init; }

    public required int CycleCount { get; init; }

    public required int ErrorSpanCount { get; init; }

    /// <summary>
    /// The number of spans that carry an exception event but are not marked as failed.
    /// These exceptions were recorded and handled, so no error count includes them.
    /// They often explain a slow trace that has no errors.
    /// </summary>
    public required int HandledExceptionCount { get; init; }

    /// <summary>Error spans grouped by what went wrong, so that many identical 404s become one entry.</summary>
    public required ImmutableArray<ErrorClass> ErrorClasses { get; init; }

    /// <summary>
    /// Error spans to show in full, with their attributes and events.
    /// The samples are taken from each of the <see cref="ErrorClasses"/> in turn.
    /// </summary>
    public required ImmutableArray<SpanData> ErrorSamples { get; init; }

    public required ImmutableArray<NameCost> TimeByName { get; init; }

    public required ImmutableArray<NameCost> Outliers { get; init; }

    public required int MaxDepth { get; init; }

    public required int WidestFanOut { get; init; }

    public required string? WidestFanOutName { get; init; }

    public required string? WidestFanOutSpanId { get; init; }

    /// <summary>Names that appear more than once on a single root to leaf path.</summary>
    public required ImmutableArray<string> RecursiveNames { get; init; }

    /// <summary>Stretches inside the trace's window during which no span at all was running.</summary>
    public required ImmutableArray<DeadTime> Gaps { get; init; }

    public required AttributeSummary Attributes { get; init; }

    public static TraceSummary Build(TraceItem trace, SpanTree tree, TraceSummaryOptions options)
    {
        var spans = trace.Spans;

        var byName = new Dictionary<string, List<SpanNode>>(StringComparer.Ordinal);
        var widest = (SpanNode?)null;

        foreach (var node in tree.EnumerateDepthFirst())
        {
            if (!byName.TryGetValue(node.Span.Name, out var group))
            {
                byName[node.Span.Name] = group = [];
            }

            group.Add(node);

            if (node.Children.Length > (widest?.Children.Length ?? 0))
            {
                widest = node;
            }
        }

        var costs = BuildCosts(byName, trace.Duration.TotalMilliseconds);
        var errorSpans = FindErrors(spans, options.ErrorExclusions);
        var errorClasses = ClassifyErrors(errorSpans);

        return new TraceSummary()
        {
            TraceId = trace.Id,
            RootSpanName = trace.RootSpan?.Name,
            Start = trace.Start,
            DurationMs = trace.Duration.TotalMilliseconds,
            SpanCount = spans.Length,
            DistinctSpanNames = byName.Count,
            Services =
            [
                .. spans
                    .Select(span => span.TryGetAttributeValue("service.name")?.ToString())
                    .OfType<string>()
                    .Where(name => name.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ],
            ForestTopCount = tree.Roots.Length,
            OrphanCount = tree.OrphanCount,
            CycleCount = tree.CycleCount,
            ErrorSpanCount = errorSpans.Count,
            HandledExceptionCount = spans.Count(span =>
                span.StatusCode is not OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error
                && span.Events.Any(spanEvent =>
                    string.Equals(spanEvent.Name, EXCEPTION_EVENT_NAME, StringComparison.Ordinal)
                )
            ),
            ErrorClasses = errorClasses,
            ErrorSamples = TakeErrorSamples(errorClasses, options.ErrorLimit),
            TimeByName =
            [
                .. costs.OrderByDescending(cost => cost.SelfMs).Take(options.TopCount),
            ],
            Outliers =
            [
                .. costs
                    .Where(cost =>
                        cost.SelfDurations.Count >= options.OutlierMinimumSamples
                        && cost.SelfDurations.TailRatio >= options.OutlierTailRatio
                    )
                    .OrderByDescending(cost => cost.SelfDurations.MaxMs)
                    .Take(options.TopCount),
            ],
            MaxDepth = tree.MaxDepth,
            WidestFanOut = widest?.Children.Length ?? 0,
            WidestFanOutName = widest?.Span.Name,
            WidestFanOutSpanId = widest?.Span.Id,
            RecursiveNames = FindRecursiveNames(tree),
            Gaps = FindDeadTime(spans, options.MinimumGapMs, options.TopCount),
            Attributes = AttributeSummary.Build(spans),
        };
    }

    private static List<NameCost> BuildCosts(
        Dictionary<string, List<SpanNode>> byName,
        double traceDurationMs
    )
    {
        var costs = new List<NameCost>(byName.Count);

        foreach (var (name, nodes) in byName)
        {
            var durations = new List<double>(nodes.Count);
            var selfDurations = new List<double>(nodes.Count);
            var selfMs = 0d;
            var errorCount = 0;
            var slowest = nodes[0];

            foreach (var node in nodes)
            {
                durations.Add(node.DurationMs);
                selfDurations.Add(node.SelfTimeMs);
                selfMs += node.SelfTimeMs;

                if (node.HasError)
                {
                    errorCount++;
                }

                if (node.SelfTimeMs > slowest.SelfTimeMs)
                {
                    slowest = node;
                }
            }

            costs.Add(
                new NameCost()
                {
                    Name = name,
                    Durations = DurationStatistics.From(durations),
                    SelfDurations = DurationStatistics.From(selfDurations),
                    SelfMs = selfMs,
                    ErrorCount = errorCount,
                    SlowestSpanId = slowest.Span.Id,
                    // A share of the trace's wall clock time, not of the summed durations of every span.
                    // In a parallel trace, the summed durations can be many times the time that elapsed.
                    SelfPercent = traceDurationMs > 0 ? 100 * selfMs / traceDurationMs : 0,
                }
            );
        }

        return costs;
    }

    /// <summary>
    /// Reads an attribute such as <c>exception.type</c> from the span's <c>exception</c> events,
    /// which is where the OpenTelemetry convention puts it.
    /// Returns the first non-empty value, or null when no exception event has one.
    /// Exception attributes set on the span itself are not read.
    /// </summary>
    private static string? TryGetExceptionAttribute(SpanData span, string key)
    {
        foreach (var spanEvent in span.Events)
        {
            if (
                string.Equals(spanEvent.Name, EXCEPTION_EVENT_NAME, StringComparison.Ordinal)
                && spanEvent.Attributes.TryGetValue(key, out var value)
                && value?.ToString() is { Length: > 0 } text
            )
            {
                return text;
            }
        }

        return null;
    }

    private static List<SpanData> FindErrors(IEnumerable<SpanData> spans, AttributeMatcher exclusions) =>
        [
            .. spans.Where(span =>
                span.StatusCode is OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error
                && !exclusions.Matches(span)
            ),
        ];

    /// <summary>
    /// Groups error spans by span name, error type and HTTP status code.
    /// Without grouping, one endpoint that fails thousands of times would fill every error sample.
    /// ASP.NET reports many ordinary 4xx responses as errors, so that case is common.
    /// </summary>
    private static ImmutableArray<ErrorClass> ClassifyErrors(List<SpanData> errorSpans)
    {
        var classes = new Dictionary<(string, string?, string?), List<SpanData>>();

        foreach (var span in errorSpans)
        {
            var key = (
                span.Name,
                span.TryGetAttributeValue("error.type")?.ToString()
                    ?? TryGetExceptionAttribute(span, "exception.type"),
                span.TryGetAttributeValue("http.response.status_code")?.ToString()
            );

            if (!classes.TryGetValue(key, out var members))
            {
                classes[key] = members = [];
            }

            members.Add(span);
        }

        return
        [
            .. classes
                .Select(entry => new ErrorClass()
                {
                    SpanName = entry.Key.Item1,
                    ErrorType = entry.Key.Item2,
                    HttpStatusCode = entry.Key.Item3,
                    Count = entry.Value.Count,
                    Message = string.IsNullOrEmpty(entry.Value[0].StatusMessage)
                        ? TryGetExceptionAttribute(entry.Value[0], "exception.message")
                        : entry.Value[0].StatusMessage,
                    Members = [.. entry.Value],
                })
                .OrderByDescending(errorClass => errorClass.Count)
                .ThenBy(errorClass => errorClass.SpanName, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Takes up to <paramref name="limit"/> error samples, one from each class in turn.
    /// Taking a class at a time means ten samples show ten different problems,
    /// not ten copies of the most frequent one.
    /// </summary>
    private static ImmutableArray<SpanData> TakeErrorSamples(
        ImmutableArray<ErrorClass> classes,
        int limit
    )
    {
        var samples = ImmutableArray.CreateBuilder<SpanData>();

        for (var round = 0; samples.Count < limit; round++)
        {
            var exhausted = true;

            foreach (var errorClass in classes)
            {
                if (round >= errorClass.Members.Length)
                {
                    continue;
                }

                exhausted = false;
                samples.Add(errorClass.Members[round]);

                if (samples.Count == limit)
                {
                    break;
                }
            }

            if (exhausted)
            {
                break;
            }
        }

        return samples.ToImmutable();
    }

    /// <summary>
    /// Finds the names that appear more than once on a single root to leaf path.
    /// </summary>
    private static ImmutableArray<string> FindRecursiveNames(SpanTree tree)
    {
        var recursive = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in tree.EnumerateDepthFirst())
        {
            if (recursive.Contains(node.Span.Name))
            {
                continue;
            }

            for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (string.Equals(ancestor.Span.Name, node.Span.Name, StringComparison.Ordinal))
                {
                    recursive.Add(node.Span.Name);

                    break;
                }
            }
        }

        return [.. recursive.Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Finds the stretches within the trace's window that no span covers.
    /// Returns at most <paramref name="limit"/> gaps of at least <paramref name="minimumMs"/>, longest first.
    /// </summary>
    private static ImmutableArray<DeadTime> FindDeadTime(
        IEnumerable<SpanData> spans,
        double minimumMs,
        int limit
    )
    {
        var intervals = spans
            .Select(span => (Start: span.StartTimeMs, End: span.EndTimeMs))
            .OrderBy(interval => interval.Start)
            .ToArray();

        if (intervals.Length is 0)
        {
            return [];
        }

        var gaps = new List<DeadTime>();
        var traceStart = intervals[0].Start;
        var cursor = intervals[0].End;

        foreach (var interval in intervals)
        {
            if (interval.Start - cursor >= minimumMs)
            {
                gaps.Add(
                    new DeadTime()
                    {
                        StartMs = cursor - traceStart,
                        DurationMs = interval.Start - cursor,
                    }
                );
            }

            if (interval.End > cursor)
            {
                cursor = interval.End;
            }
        }

        return [.. gaps.OrderByDescending(gap => gap.DurationMs).Take(limit)];
    }
}

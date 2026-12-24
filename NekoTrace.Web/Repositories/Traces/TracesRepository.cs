namespace NekoTrace.Web.Repositories.Traces;

using Google.Protobuf;
using Google.Protobuf.Collections;
using NekoTrace.Web.Configuration;
using NekoTrace.Web.Utilities;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;

public sealed class TracesRepository : IDisposable
{
    private readonly ConfigurationManager mConfiguration;
    private readonly Timer mTrimTimer;

    private readonly BetterReaderWriterLock mTracesLock = new();

    private readonly Dictionary<string, TraceItem> mTracesById = [];
    private readonly ConcurrentDictionary<string, SpanRepository> mSpansByName = [];

    private string? mLastTraceIngestFilterRaw;
    private TraceFilter mParsedTraceIngestFilter = TraceFilter.Empty;

    public TracesRepository(ConfigurationManager configuration)
    {
        mConfiguration = configuration;
        mTrimTimer = new Timer(this.mTrimTimer_Tick, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public event Action? TracesChanged;

    public IQueryable<TraceItem> Traces { get; private set; } =
        Array.Empty<TraceItem>().AsQueryable();

    public IReadOnlyDictionary<string, SpanRepository> SpanRepositoriesByName => mSpansByName;

    public TraceItem? TryGetTrace(string id)
    {
        using var readLock = mTracesLock.Read();

        return mTracesById.TryGetValue(id, out var trace)
            ? trace
            : null;
    }

    internal TraceItem GetOrAddTrace(ByteString traceId) =>
        this.GetOrAddTrace(TraceIds.ToHex(traceId));

    internal TraceItem GetOrAddTrace(string stringId)
    {
        using var readLock = mTracesLock.UpgradeableRead();

        if (!mTracesById.TryGetValue(stringId, out var trace))
        {
            using var writeLock = mTracesLock.Write();

            if (!mTracesById.TryGetValue(stringId, out trace))
            {
                trace = mTracesById[stringId] = new TraceItem() { Id = stringId, Repository = this };
                this.Traces = mTracesById.Values.ToArray().AsQueryable();
            }
        }

        return trace;
    }

    internal void AddSpan(SpanData span)
    {
        mSpansByName
            .GetOrAdd(
                span.Name,
                (_) => new SpanRepository()
            )
            .AddSpan(span);
    }

    internal void OnTraceChanged()
    {
        this.TracesChanged?.Invoke();
    }

    internal void RemoveTrace(TraceItem trace)
    {
        using (var writeLock = mTracesLock.Write())
        {
            if (!mTracesById.Remove(trace.Id))
            {
                return;
            }

            this.RemoveTraceSpans(trace);

            this.Traces = mTracesById.Values.ToArray().AsQueryable();
        }

        this.TracesChanged?.Invoke();
    }

    internal ExportTraceServiceResponse ProcessTraces(
        ExportTraceServiceRequest request
    )
    {
        var spansByTrace = new Dictionary<TraceItem, List<SpanData>>(ReferenceEqualityComparer.Instance);

        foreach (var resourceSpan in request.ResourceSpans)
        {
            var resource = resourceSpan.Resource ?? new Resource();
            var resourceAttributes =
                ConvertAttributes(resource.Attributes)
                    .ToArray();

            foreach (var scopeSpan in resourceSpan.ScopeSpans)
            {
                // OTLP defines an unset scope as equivalent to a scope with an empty name.
                var scope = scopeSpan.Scope ?? new InstrumentationScope();
                var scopeAttributes =
                    ConvertAttributes(scope.Attributes)
                        .Concat(
                            [
                                new("otel.library.name", scope.Name),
                                new("otel.library.version", scope.Version),
                            ]
                        );

                foreach (var span in scopeSpan.Spans)
                {
                    var trace = this.GetOrAddTrace(span.TraceId);

                    if (!spansByTrace.TryGetValue(trace, out var traceSpans))
                    {
                        spansByTrace[trace] = traceSpans = [];
                    }

                    traceSpans.Add(ConvertSpan(span, scopeAttributes.Concat(resourceAttributes)));
                }
            }
        }

        foreach (var (trace, traceSpans) in spansByTrace)
        {
            trace.AddSpans(traceSpans);
        }

        // Apply ingest filter to touched traces
        var config = NekoTraceConfiguration.Get(mConfiguration);
        if (!string.Equals(config.TraceIngestFilter, mLastTraceIngestFilterRaw, StringComparison.Ordinal))
        {
            mParsedTraceIngestFilter = TraceFilter.Parse(config.TraceIngestFilter);
            mLastTraceIngestFilterRaw = config.TraceIngestFilter;
        }

        var rejectedSpans = 0;
        foreach (var trace in spansByTrace.Keys)
        {
            if (mParsedTraceIngestFilter.IsRejected(trace))
            {
                this.RemoveTrace(trace);
                rejectedSpans += trace.Spans.Length;
            }
        }

        return new ExportTraceServiceResponse()
        {
            PartialSuccess = new ExportTracePartialSuccess()
            {
                RejectedSpans = rejectedSpans,
                ErrorMessage = string.Empty,
            },
        };
    }

    private void mTrimTimer_Tick(object? _)
    {
        var nekoTraceConfig = NekoTraceConfiguration.Get(mConfiguration);

        var maxSpanAge = nekoTraceConfig.MaxSpanAge;

        // Parse ingest filter
        if (!string.Equals(nekoTraceConfig.TraceIngestFilter, mLastTraceIngestFilterRaw, StringComparison.Ordinal))
        {
            mParsedTraceIngestFilter = TraceFilter.Parse(nekoTraceConfig.TraceIngestFilter);
            mLastTraceIngestFilterRaw = nekoTraceConfig.TraceIngestFilter;
        }

        var filter = mParsedTraceIngestFilter;

        using (mTracesLock.Write())
        {
            var tracesToRemove = mTracesById.Values
                .Where(t => (maxSpanAge is not null && t.Start < DateTimeOffset.Now.Subtract(maxSpanAge.Value))
                            || filter.IsRejected(t))
                .ToArray();

            if (tracesToRemove.Length is 0)
            {
                return;
            }

            foreach (var oldTrace in tracesToRemove)
            {
                mTracesById.Remove(oldTrace.Id);

                this.RemoveTraceSpans(oldTrace);
            }

            this.Traces = mTracesById.Values.ToArray().AsQueryable();
        }

        this.TracesChanged?.Invoke();
    }

    private void RemoveTraceSpans(TraceItem oldTrace)
    {
        foreach (var oldSpan in oldTrace.Spans)
        {
            if (!mSpansByName.TryGetValue(oldSpan.Name, out var spanRepository))
            {
                continue;
            }

            spanRepository.RemoveSpan(oldSpan);

            if (spanRepository.Spans.Count is 0)
            {
                mSpansByName.TryRemove(new KeyValuePair<string, SpanRepository>(oldSpan.Name, spanRepository));
            }
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

        mTrimTimer.Dispose();
        mConfiguration.Dispose();
        mTracesLock.Dispose();
    }

    private static SpanData ConvertSpan(
       OpenTelemetry.Proto.Trace.V1.Span span,
       IEnumerable<KeyValuePair<string, object?>> extraAttributes
   )
    {
        return new SpanData()
        {
            TraceId = TraceIds.ToHex(span.TraceId),
            Id = TraceIds.ToHex(span.SpanId),
            ParentSpanId = span.ParentSpanId.IsEmpty ? null : TraceIds.ToHex(span.ParentSpanId),
            Name = span.Name,
            Kind = span.Kind,
            Attributes = ToDictionarySafe(ConvertAttributes(span.Attributes).Concat(extraAttributes)),
            StartTime = TimeFromUnixNano(span.StartTimeUnixNano),
            StartTimeMs = span.StartTimeUnixNano / 1_000_000.0,
            EndTime = TimeFromUnixNano(span.EndTimeUnixNano),
            EndTimeMs = span.EndTimeUnixNano / 1_000_000.0,
            StatusCode = span.Status?.Code ?? StatusCode.Unset,
            StatusMessage = span.Status?.Message,
            TraceState = span.TraceState,
            Events =
            [
                .. span.Events.Select(e => new SpanEvent()
                {
                    Name = e.Name,
                    Time = TimeFromUnixNano(e.TimeUnixNano),
                    Attributes = ToDictionarySafe(ConvertAttributes(e.Attributes)),
                }),
            ],
            Links =
            [
                .. span.Links.Select(l => new SpanLink()
                {
                    TraceId = l.TraceId.IsEmpty ? null : TraceIds.ToHex(l.TraceId),
                    SpanId = l.SpanId.IsEmpty ? null : TraceIds.ToHex(l.SpanId),
                    Attributes = ToDictionarySafe(ConvertAttributes(l.Attributes)),
                }),
            ],
        };
    }

    private static DateTimeOffset TimeFromUnixNano(ulong time) =>
        DateTimeOffset.UnixEpoch.AddTicks(Convert.ToInt64(time / 100));

    /// <summary>
    /// Converts an OTLP value to a string, bool, long, double, <see cref="JsonElement"/> or null.
    /// Null means that the value is unset.
    /// Arrays and key-value lists become JSON elements.
    /// Bytes become a base64 string, and NaN and the infinities become strings of their names.
    /// OpenTelemetry recommends those strings for formats that have no bytes type or non-finite numbers.
    /// </summary>
    private static object? ConvertAnyValue(AnyValue? value)
    {
        return value?.ValueCase switch
        {
            null or AnyValue.ValueOneofCase.None => null,
            AnyValue.ValueOneofCase.StringValue => value.StringValue,
            AnyValue.ValueOneofCase.BoolValue => value.BoolValue,
            AnyValue.ValueOneofCase.IntValue => value.IntValue,
            // JsonSerializer throws on a double that isn't finite.
            AnyValue.ValueOneofCase.DoubleValue when !double.IsFinite(value.DoubleValue) =>
                value.DoubleValue.ToString(CultureInfo.InvariantCulture),
            AnyValue.ValueOneofCase.DoubleValue => value.DoubleValue,
            AnyValue.ValueOneofCase.ArrayValue => ToJsonElement(value.ArrayValue.Values.Select(ConvertAnyValue)),
            AnyValue.ValueOneofCase.KvlistValue =>
                ToJsonElement(ToDictionarySafe(ConvertAttributes(value.KvlistValue.Values))),
            AnyValue.ValueOneofCase.BytesValue => value.BytesValue.ToBase64(),
            _ => throw new Exception("Unknown content"),
        };
    }

    private static JsonElement ToJsonElement<T>(T value) =>
        // The trace file options make the element's text the same as after a round trip through a file.
        JsonSerializer.SerializeToElement(value, TraceSerializableData.SerializerOptions);

    private static IEnumerable<KeyValuePair<string, object?>> ConvertAttributes(
        RepeatedField<KeyValue> attributes
    ) =>
        attributes.Select(e => new KeyValuePair<string, object?>(e.Key, ConvertAnyValue(e.Value)));

    private static Dictionary<string, object?> ToDictionarySafe(
        IEnumerable<KeyValuePair<string, object?>> attributes
    ) =>
        attributes.DistinctBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary();
}

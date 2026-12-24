namespace NekoTrace.Tests.Repositories;

using Google.Protobuf;
using Google.Protobuf.Reflection;
using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using System.Collections;
using System.Text.Json;
using Xunit;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;
using OtlpSpan = OpenTelemetry.Proto.Trace.V1.Span;

/// <summary>
/// Checks that ingest stores every field of an OTLP span, its resource and its instrumentation scope,
/// except the ones listed here.
/// </summary>
/// <remarks>
/// The messages that wrap spans, <c>ResourceSpans</c> and <c>ScopeSpans</c>, are not checked.
/// Ingest drops the <c>schema_url</c> of both.
/// </remarks>
public sealed class OtlpFieldCoverageTests
{
    /// <summary>The fields that ingest drops, by protobuf name.</summary>
    private static readonly HashSet<string> sNotStored = new(StringComparer.Ordinal)
    {
        "Span.flags",
        "Span.dropped_attributes_count",
        "Span.dropped_events_count",
        "Span.dropped_links_count",
        "Span.Event.dropped_attributes_count",
        "Span.Link.trace_state",
        "Span.Link.dropped_attributes_count",
        "Span.Link.flags",
        "Resource.dropped_attributes_count",
        "Resource.entity_refs",
        "InstrumentationScope.dropped_attributes_count",
    };

    private static readonly Dictionary<string, FieldDescriptor> sFields =
        new[]
            {
                OtlpSpan.Descriptor,
                Event.Descriptor,
                Link.Descriptor,
                Status.Descriptor,
                Resource.Descriptor,
                InstrumentationScope.Descriptor,
            }
            .SelectMany(message => message.Fields.InDeclarationOrder())
            .ToDictionary(
                field => field.FullName[(field.File.Package.Length + 1)..],
                StringComparer.Ordinal
            );

    public static TheoryData<string> FieldNames => [.. sFields.Keys];

    [Theory]
    [MemberData(nameof(FieldNames))]
    public void ProcessTraces_StoresTheFieldUnlessItIsListedAsNotStored(string fieldName)
    {
        // A field counts as stored when setting it changes what the repository holds.
        var isStored = !string.Equals(
            ToJson(StoredSpan()),
            ToJson(StoredSpan(sFields[fieldName])),
            StringComparison.Ordinal
        );

        if (sNotStored.Contains(fieldName))
        {
            Assert.False(isStored, $"{fieldName} is stored, so remove it from {nameof(sNotStored)}.");
        }
        else
        {
            Assert.True(isStored, $"{fieldName} is dropped at ingest. Store it, or add it to {nameof(sNotStored)}.");
        }
    }

    [Fact]
    public void TraceFile_KeepsEverythingThatIngestStores()
    {
        var stored = StoredSpan([.. sFields.Values]);

        var read = JsonSerializer.Deserialize<SpanData>(
            JsonSerializer.Serialize(stored, TraceSerializableData.SerializerOptions),
            TraceSerializableData.SerializerOptions
        );

        Assert.Equal(ToJson(stored), ToJson(read));
    }

    /// <summary>
    /// Ingests a span that has one event and one link, and returns the stored span.
    /// </summary>
    /// <param name="changedFields">The fields to set to a sample value first.</param>
    private static SpanData StoredSpan(params FieldDescriptor[] changedFields)
    {
        var span = Otlp.Span();
        span.Events.Add(new Event());
        span.Links.Add(new Link());

        var request = Otlp.Request(span);

        var resourceSpans = request.ResourceSpans[0];

        IMessage[] messages =
        [
            span,
            span.Events[0],
            span.Links[0],
            span.Status,
            resourceSpans.Resource,
            resourceSpans.ScopeSpans[0].Scope,
        ];

        foreach (var field in changedFields)
        {
            SetSample(messages.Single(message => message.Descriptor == field.ContainingType), field);
        }

        using var repository = Fake.TracesRepository();

        repository.ProcessTraces(request);

        return Assert.Single(Assert.Single(repository.Traces).Spans);
    }

    /// <summary>Returns every public property of the span as JSON, for comparing spans.</summary>
    private static string ToJson(SpanData? span)
    {
        // The trace file options are left out, because their link converter names each property by hand
        // and would hide a new one.
        return JsonSerializer.Serialize(span);
    }

    /// <summary>
    /// Sets the field to a value that differs from the one <see cref="StoredSpan"/> starts with.
    /// </summary>
    private static void SetSample(IMessage message, FieldDescriptor field)
    {
        if (field.IsRepeated)
        {
            ((IList)field.Accessor.GetValue(message)).Add(Sample(field));
        }
        else
        {
            field.Accessor.SetValue(message, Sample(field));
        }
    }

    private static object Sample(FieldDescriptor field) =>
        field.FieldType switch
        {
            FieldType.String => "sample",
            FieldType.Bytes => Otlp.Bytes(Otlp.CHILD_SPAN_ID),
            FieldType.UInt32 or FieldType.Fixed32 => 1u,
            // Large enough to survive ingest rounding times to 100 ns.
            FieldType.Fixed64 => 1_000_000_000ul,
            FieldType.Enum => Enum.ToObject(field.EnumType.ClrType, field.EnumType.Values[^1].Number),
            FieldType.Message => SampleMessage(field.MessageType),
            _ => throw new NotSupportedException($"Add a sample value for {field.FieldType} fields."),
        };

    private static IMessage SampleMessage(MessageDescriptor type)
    {
        if (type == KeyValue.Descriptor)
        {
            return Otlp.Attribute("sample.key", "sample");
        }

        var message = type.Parser.ParseFrom(ByteString.Empty);

        foreach (var field in type.Fields.InDeclarationOrder())
        {
            SetSample(message, field);
        }

        return message;
    }
}

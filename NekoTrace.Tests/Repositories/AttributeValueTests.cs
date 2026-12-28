namespace NekoTrace.Tests.Repositories;

using NekoTrace.Tests.TestData;
using NekoTrace.Web.Repositories.Traces;
using OpenTelemetry.Proto.Common.V1;
using System.Globalization;
using System.Text.Json;
using Xunit;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;

/// <summary>
/// Checks how each type of OTLP attribute value is stored, shown as text and sent to the trace viewer.
/// </summary>
public sealed class AttributeValueTests
{
    private const string KEY = "sample.key";

    private static readonly JsonSerializerOptions sViewerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Each row is a value in OTLP/JSON, the type that stores it, its text, and its JSON in the viewer's data.
    /// </summary>
    public static TheoryData<string, Type?, string, string> Values => new()
    {
        { """{}""", null, "", "null" },
        { """{"stringValue":"x"}""", typeof(string), "x", "\"x\"" },
        { """{"stringValue":""}""", typeof(string), "", "\"\"" },
        { """{"boolValue":false}""", typeof(bool), "False", "false" },
        { """{"intValue":"9007199254740993"}""", typeof(long), "9007199254740993", "9007199254740993" },
        { """{"doubleValue":0.5}""", typeof(double), "0.5", "0.5" },
        { """{"doubleValue":2}""", typeof(double), "2", "2" },
        { """{"doubleValue":-0.0}""", typeof(double), "-0", "-0" },
        { """{"doubleValue":1E+300}""", typeof(double), "1E+300", "1E+300" },
        { """{"doubleValue":"NaN"}""", typeof(string), "NaN", "\"NaN\"" },
        { """{"doubleValue":"-Infinity"}""", typeof(string), "-Infinity", "\"-Infinity\"" },
        { """{"bytesValue":"aGk="}""", typeof(string), "aGk=", "\"aGk=\"" },
        { """{"arrayValue":{}}""", typeof(JsonElement), "[]", "[]" },
        {
            """{"arrayValue":{"values":[{"stringValue":"x"},{"stringValue":"y"}]}}""",
            typeof(JsonElement),
            """["x","y"]""",
            """["x","y"]"""
        },
        {
            """{"arrayValue":{"values":[{"boolValue":true},{"intValue":"1"},{"doubleValue":0.5},{"doubleValue":"NaN"},{"bytesValue":"aGk="},{}]}}""",
            typeof(JsonElement),
            """[true,1,0.5,"NaN","aGk=",null]""",
            """[true,1,0.5,"NaN","aGk=",null]"""
        },
        { """{"kvlistValue":{}}""", typeof(JsonElement), "{}", "{}" },
        {
            """{"kvlistValue":{"values":[{"key":"b","value":{"intValue":"1"}},{"key":"a"}]}}""",
            typeof(JsonElement),
            """{"b":1,"a":null}""",
            """{"b":1,"a":null}"""
        },
        {
            """{"kvlistValue":{"values":[{"key":"a","value":{"intValue":"1"}},{"key":"a","value":{"intValue":"2"}}]}}""",
            typeof(JsonElement),
            """{"a":1}""",
            """{"a":1}"""
        },
        {
            """{"arrayValue":{"values":[{"kvlistValue":{"values":[{"key":"k","value":{"arrayValue":{"values":[{"stringValue":"x"}]}}}]}}]}}""",
            typeof(JsonElement),
            """[{"k":["x"]}]""",
            """[{"k":["x"]}]"""
        },
    };

    [Fact]
    public void Values_HasEveryOtlpType()
    {
        var covered = Values.Select(row => AnyValue.Parser.ParseJson(row.Data.Item1).ValueCase);

        Assert.Equal(Enum.GetValues<AnyValue.ValueOneofCase>().Order(), covered.Distinct().Order());
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void ProcessTraces_ConvertsTheValueWhereverItIs(
        string otlpJson,
        Type? expectedType,
        string expectedText,
        string expectedViewerJson
    )
    {
        var span = StoredSpan(otlpJson);

        Assert.All(
            ValuesOf(span),
            value => AssertValue(value, expectedType, expectedText, expectedViewerJson)
        );
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void TraceFile_KeepsTheValue(
        string otlpJson,
        Type? expectedType,
        string expectedText,
        string expectedViewerJson
    )
    {
        Assert.All(
            ValuesOf(ThroughATraceFile(StoredSpan(otlpJson))),
            value => AssertValue(value, expectedType, expectedText, expectedViewerJson)
        );
    }

    [Theory]
    [InlineData("café & <b>")]
    [InlineData("🚀")]
    // An ideographic space, a no-break space, a zero width no-break space and a private use character.
    [InlineData("東京\u3000太郎\u00A0\uFEFF\uE000")]
    public void ArrayText_IsNotEscaped(string text)
    {
        AssertArrayText(text, expectedJsonString: text);
    }

    [Theory]
    [InlineData("a\"b", """a\"b""")]
    [InlineData("a\nb", """a\nb""")]
    [InlineData("a\u0001b", """a\u0001b""")]
    // A backslash followed by text that looks like an escape.
    [InlineData("""\u3000\uD83D\uDE80""", """\\u3000\\uD83D\\uDE80""")]
    public void ArrayText_KeepsTheEscapesThatJsonNeeds(string text, string expectedJsonString)
    {
        AssertArrayText(text, expectedJsonString);
    }

    private static void AssertArrayText(string text, string expectedJsonString)
    {
        var value = new AnyValue() { ArrayValue = new ArrayValue() { Values = { new AnyValue() { StringValue = text } } } };

        var span = StoredSpan(value.ToString());

        Assert.All(
            [.. ValuesOf(span), .. ValuesOf(ThroughATraceFile(span))],
            stored => Assert.Equal($"""["{expectedJsonString}"]""", stored?.ToString())
        );
    }

    /// <summary>
    /// Ingests a span that has the value as a span, scope, resource, event and link attribute.
    /// </summary>
    private static SpanData StoredSpan(string otlpJson)
    {
        KeyValue Attribute(string key) => new() { Key = key, Value = AnyValue.Parser.ParseJson(otlpJson) };

        var span = Otlp.Span();
        span.Attributes.Add(Attribute(KEY));
        span.Events.Add(new Event() { Attributes = { Attribute(KEY) } });
        span.Links.Add(new Link() { Attributes = { Attribute(KEY) } });

        using var repository = Fake.TracesRepository();

        // A span's own attribute hides a scope or resource attribute with the same key.
        repository.ProcessTraces(
            Otlp.Request([Attribute("resource." + KEY)], [Attribute("scope." + KEY)], span)
        );

        return Assert.Single(Assert.Single(repository.Traces).Spans);
    }

    private static object?[] ValuesOf(SpanData span) =>
    [
        span.Attributes[KEY],
        span.Attributes["resource." + KEY],
        span.Attributes["scope." + KEY],
        Assert.Single(span.Events).Attributes[KEY],
        Assert.Single(span.Links).Attributes[KEY],
    ];

    private static SpanData ThroughATraceFile(SpanData span)
    {
        var read = JsonSerializer.Deserialize<SpanData>(
            JsonSerializer.Serialize(span, TraceSerializableData.SerializerOptions),
            TraceSerializableData.SerializerOptions
        );

        Assert.NotNull(read);

        return read;
    }

    private static void AssertValue(
        object? value,
        Type? expectedType,
        string expectedText,
        string expectedViewerJson
    )
    {
        Assert.Equal(expectedType, value?.GetType());
        Assert.Equal(expectedText, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
        Assert.Equal(expectedViewerJson, JsonSerializer.Serialize(value, sViewerOptions));
    }
}

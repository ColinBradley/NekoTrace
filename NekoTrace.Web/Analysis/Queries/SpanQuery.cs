namespace NekoTrace.Web.Analysis.Queries;

using Microsoft.AspNetCore.Http;
using NekoTrace.Web.Repositories.Traces;
using NekoTrace.Web.Utilities;
using System.Globalization;
using System.IO.Enumeration;
using static OpenTelemetry.Proto.Trace.V1.Span.Types;

/// <summary>
/// Which spans an endpoint should return.
/// It is the span level counterpart to <c>TraceFilter</c>.
/// Like <c>TraceFilter</c>, it is parsed from a query string,
/// and a value that cannot be read is ignored rather than reported as an error.
/// </summary>
internal sealed record SpanQuery
{
    public static readonly SpanQuery Empty = new();

    /// <summary>A wildcard pattern for the span name using <c>*</c> and <c>?</c>, matched case insensitively.</summary>
    public string? Name { get; init; }

    /// <summary>The minimum span duration in seconds, the same unit that <c>TraceFilter</c> uses.</summary>
    public double? DurationMinimum { get; init; }

    /// <summary>The maximum span duration in seconds.</summary>
    public double? DurationMaximum { get; init; }

    public bool? HasError { get; init; }

    public SpanKind? Kind { get; init; }

    /// <summary>Only spans that started at or after this instant.</summary>
    public DateTimeOffset? StartedAfter { get; init; }

    /// <summary>Only spans that started at or before this instant.</summary>
    public DateTimeOffset? StartedBefore { get; init; }

    public AttributeMatcher Attributes { get; init; } = AttributeMatcher.Empty;

    public bool IsEmpty =>
        this.Name is null
        && this.DurationMinimum is null
        && this.DurationMaximum is null
        && this.HasError is null
        && this.Kind is null
        && this.StartedAfter is null
        && this.StartedBefore is null
        && this.Attributes.IsEmpty;

    public static SpanQuery Parse(IQueryCollection query)
    {
        var result = new SpanQuery();

        if (query.TryGetValue("name", out var name) && name.FirstOrDefault() is { Length: > 0 } namePattern)
        {
            result = result with { Name = namePattern };
        }

        // Durations are parsed through InputValues, not a bare TryParse, because a query string is always invariant.
        // Request localization sets CurrentCulture from the caller's Accept-Language.
        // A bare parse would then silently misread '1.5' for a caller whose culture groups digits with a dot.
        if (
            query.TryGetValue("minDuration", out var minimum)
            && InputValues.TryParseDouble(minimum.FirstOrDefault()) is { } minimumSeconds
        )
        {
            result = result with { DurationMinimum = minimumSeconds };
        }

        if (
            query.TryGetValue("maxDuration", out var maximum)
            && InputValues.TryParseDouble(maximum.FirstOrDefault()) is { } maximumSeconds
        )
        {
            result = result with { DurationMaximum = maximumSeconds };
        }

        if (query.TryGetValue("hasError", out var hasError) && bool.TryParse(hasError.FirstOrDefault(), out var error))
        {
            result = result with { HasError = error };
        }

        if (
            query.TryGetValue("kind", out var kind)
            && Enum.TryParse<SpanKind>(kind.FirstOrDefault(), ignoreCase: true, out var parsedKind)
        )
        {
            result = result with { Kind = parsedKind };
        }

        if (
            query.TryGetValue("startedAfter", out var after)
            && DateTimeOffset.TryParse(
                after.FirstOrDefault(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var startedAfter
            )
        )
        {
            result = result with { StartedAfter = startedAfter };
        }

        if (
            query.TryGetValue("startedBefore", out var before)
            && DateTimeOffset.TryParse(
                before.FirstOrDefault(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var startedBefore
            )
        )
        {
            result = result with { StartedBefore = startedBefore };
        }

        if (query.TryGetValue("attributeFilter", out var attributes))
        {
            result = result with { Attributes = AttributeMatcher.Parse(attributes.FirstOrDefault()) };
        }

        return result;
    }

    /// <summary>
    /// Parses a timestamp from a caller, or returns null when the value cannot be read.
    /// A timestamp with no offset is read as UTC, because no browser on this side of the app supplies a time zone.
    /// </summary>
    public static DateTimeOffset? ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed
            : null;

    public bool Matches(SpanData span)
    {
        if (
            this.Name is { } pattern
            && !FileSystemName.MatchesSimpleExpression(pattern, span.Name, ignoreCase: true)
        )
        {
            return false;
        }

        var durationSeconds = span.Duration.TotalSeconds;

        if (this.DurationMinimum is { } minimum && durationSeconds < minimum)
        {
            return false;
        }

        if (this.DurationMaximum is { } maximum && durationSeconds > maximum)
        {
            return false;
        }

        if (
            this.HasError is { } hasError
            && hasError != (span.StatusCode is OpenTelemetry.Proto.Trace.V1.Status.Types.StatusCode.Error)
        )
        {
            return false;
        }

        if (this.Kind is { } kind && span.Kind != kind)
        {
            return false;
        }

        if (this.StartedAfter is { } after && span.StartTime < after)
        {
            return false;
        }

        if (this.StartedBefore is { } before && span.StartTime > before)
        {
            return false;
        }

        return this.Attributes.IsEmpty || this.Attributes.Matches(span);
    }
}

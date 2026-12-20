namespace NekoTrace.Web.Analysis.Formatting;

using System.Collections.Immutable;

/// <summary>
/// Decides which attribute keys are printed, by key prefix.
/// It is parsed from the <c>attributeKeys</c> parameter.
/// </summary>
/// <remarks>
/// <para>
/// The parameter is named <c>attributeKeys</c> everywhere, and must not be named <c>attributeFilter</c>.
/// <c>attributeFilter</c>, <c>spanAttributeFilter</c> and <c>errorAttributeFilter</c> already exist.
/// Those are <see cref="Queries.AttributeMatcher"/> predicates on <c>key=value</c>.
/// They decide which spans come back.
/// <c>attributeKeys</c> decides which attributes of the matched spans are printed.
/// </para>
/// <para>
/// The default exclusions are keys that take a few values within a response but mean little,
/// such as <c>otel.library.name</c> and <c>otel.library.version</c>.
/// <see cref="AttributeSummary"/> hoists only keys that have one value across the whole response, so it leaves these.
/// Left in, they take up a large share of every line.
/// The output states the exclusion, and <c>attributeKeys=*</c> brings the keys back.
/// </para>
/// </remarks>
internal sealed record AttributeSelector
{
    private static readonly ImmutableArray<string> sDefaultExclusions =
    [
        "otel.library.",
        "telemetry.sdk.",
    ];

    public static readonly AttributeSelector Default = new();

    /// <summary>Keys starting with any of these are dropped. Ignored when <see cref="Included"/> is set.</summary>
    public ImmutableArray<string> Excluded { get; init; } = sDefaultExclusions;

    /// <summary>When set, only keys starting with one of these are kept.</summary>
    public ImmutableArray<string>? Included { get; init; }

    /// <summary>
    /// Parses the value of the <c>attributeKeys</c> parameter.
    /// The value is a comma separated list of key prefixes, such as <c>http.*,db.statement</c>.
    /// A trailing <c>*</c> on a prefix is optional.
    /// A bare <c>*</c> keeps every key, including the keys excluded by default.
    /// A missing value, or one with no prefixes in it, returns <see cref="Default"/>.
    /// </summary>
    /// <remarks>
    /// "Every key" is spelled <c>*</c> rather than a word such as <c>all</c>,
    /// because a word would be read as a key prefix and could match real keys.
    /// There is no value for "no keys".
    /// <see cref="SpanRenderOptions.IncludeAttributes"/> turns attributes off.
    /// </remarks>
    public static AttributeSelector Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Default;
        }

        if (value.Trim() is "*")
        {
            return new AttributeSelector() { Excluded = [] };
        }

        var included = value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(prefix => prefix.TrimEnd('*'))
            .Where(prefix => prefix.Length > 0)
            .ToImmutableArray();

        return included.IsEmpty
            ? Default
            : new AttributeSelector() { Included = included, Excluded = [] };
    }

    public bool Includes(string key)
    {
        if (this.Included is { } included)
        {
            return included.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        return !this.Excluded.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Returns a note that tells the reader which attributes were left out, or null when none were.</summary>
    public string? Explain() =>
        this switch
        {
            { Included: { } included } =>
                "only attributes matching " + Patterns(included) + " shown (attributeKeys=* for the rest)",
            { Excluded.IsEmpty: false } =>
                "attributes matching " + Patterns(this.Excluded)
                    + " omitted (attributeKeys=* to include them)",
            _ => null,
        };

    private static string Patterns(ImmutableArray<string> prefixes) =>
        string.Join(", ", prefixes.Select(prefix => prefix + "*"));
}

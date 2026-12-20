namespace NekoTrace.Web.Analysis.Formatting;

using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;
using System.Text;
using static OpenTelemetry.Proto.Trace.V1.Status.Types;

/// <summary>
/// Renders views as tab separated rows, one per span, trace or call path.
/// Each field is in the same column on every row.
/// </summary>
/// <remarks>
/// This rendering is for a caller that processes the output rather than reads it.
/// <see cref="TextFormatter"/> shows structure through indentation, which <c>grep</c> loses.
/// This rendering puts the structure in the <c>depth</c>, <c>parent</c> and <c>path</c> columns instead,
/// so it survives filtering, sorting and counting.
/// <para>
/// The format keeps three rules:
/// </para>
/// <list type="bullet">
/// <item>Every row has the same number of tab separated fields.
/// The variable length part comes last, joined into one field, so <c>cut -f5</c> means the same on every row.</item>
/// <item>Numbers are bare and culture invariant, in one unit that the column name states.
/// The format exists to be sorted, and <see cref="Units.Duration"/>'s per-value unit sorts wrongly.</item>
/// <item>Every line that is not data is a comment line starting with <c>#</c>.
/// So <c>grep -v '^#'</c> leaves exactly the rows, and counting them needs no other filtering.</item>
/// </list>
/// <para>
/// Spans are never merged into <c>×N</c> groups here, whatever the caller asked for,
/// because the format promises one row per span.
/// <c>TraceViews</c> builds the tree for this format with collapsing off.
/// </para>
/// </remarks>
internal static class FlatFormatter
{
    private const char FIELD = '\t';

    /// <summary>Stands in for an empty field, so no field is ever the empty string.</summary>
    private const char NONE = '-';

    private const int VALUE_LENGTH = 200;
    private const int EVENT_VALUE_LENGTH = 400;

    /// <summary>The longest path field printed, set well above the length of any real call path.</summary>
    private const int PATH_LENGTH = 4000;

    public static string Tree(
        TreeViewResult result,
        SpanIdShortener ids,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        var text = new StringBuilder();

        text.AppendLine(
            "# one line per span, tab separated, every span individually. Lines starting # are notes."
        );
        text.AppendLine("# times are bare invariant milliseconds; offsets are from the start of the trace.");

        AppendHeader(
            text,
            "offsetMs", "durationMs", "selfMs", "depth", "id", "parent", "kind", "status", "name", "attributes"
        );

        AppendCommonAttributes(text, attributes, selector, render, "spans");

        var stack = new Stack<(TreeNode Node, int Depth)>();

        for (var index = result.Roots.Length - 1; index >= 0; index--)
        {
            stack.Push((result.Roots[index], 0));
        }

        var orphans = 0;
        var messages = 0;

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();

            switch (node)
            {
                case TreeSpan span:
                    if (span.Node.IsOrphan)
                    {
                        orphans++;
                    }

                    if (!string.IsNullOrEmpty(span.Node.Span.StatusMessage))
                    {
                        messages++;
                    }

                    AppendSpanLine(text, span, depth, ids, attributes, selector, render);

                    for (var index = span.Children.Length - 1; index >= 0; index--)
                    {
                        stack.Push((span.Children[index], depth + 1));
                    }

                    break;

                case TreeGroup group:
                    // TraceViews turns collapsing off for this format, so no group should reach here.
                    // A group that does is printed as a note rather than a row,
                    // because its members are already merged and can't be listed.
                    // A group printed as a row would read as one span that took the whole group's time.
                    text.Append("# ").Append(Units.Count(group.Merged.Count))
                        .Append(" spans named ").Append(group.Merged.Name)
                        .AppendLine(" were merged before this rendering and cannot be listed individually.");

                    break;

                default:
                    break;
            }
        }

        AppendFooter(text, result, render.IncludeAttributes ? selector : null, orphans, messages, render.IncludeEvents);

        return text.ToString();
    }

    /// <summary>
    /// Renders the profile as one row per merged call path, with the path in a column instead of in indentation.
    /// </summary>
    /// <remarks>
    /// A line that <c>grep</c> matches still shows the whole path that led to its node.
    /// Finding the largest self time is a <c>sort -t$'\t' -k2 -rn</c>.
    /// <para>
    /// The names in a path are joined with <c>;</c>, as in Brendan Gregg's collapsed-stack format.
    /// So <c>awk -F'\t' '{print $10, $1}'</c> prints stacks weighted by total time, ready for a flame graph.
    /// <c>cut -f10,1</c> doesn't work for this,
    /// because <c>cut</c> prints fields in file order and so puts the weight first.
    /// A span name that contains <c>;</c> makes its path ambiguous.
    /// <c>/</c> would be a worse separator, because it appears in every Orleans grain name.
    /// </para>
    /// </remarks>
    public static string Profile(ImmutableArray<ProfileRow> rows)
    {
        var text = new StringBuilder();

        text.AppendLine("# one line per merged call path, tab separated. Lines starting # are notes.");
        text.AppendLine(
            "# times are bare invariant milliseconds, summed over the spans merged into each node."
        );

        AppendHeader(
            text,
            "totalMs", "selfMs", "count", "p50Ms", "p95Ms", "maxMs", "errors", "shapes", "depth", "path"
        );

        foreach (var row in rows)
        {
            text.Append(Units.Milliseconds(row.TotalMs)).Append(FIELD)
                .Append(Units.Milliseconds(row.SelfMs)).Append(FIELD)
                .Append(Units.Number(row.Count)).Append(FIELD)
                .Append(Units.Milliseconds(row.MedianMs)).Append(FIELD)
                .Append(Units.Milliseconds(row.P95Ms)).Append(FIELD)
                .Append(Units.Milliseconds(row.MaxMs)).Append(FIELD)
                .Append(Units.Number(row.ErrorCount)).Append(FIELD)
                .Append(Units.Number(row.DistinctChildShapes)).Append(FIELD)
                .Append(Units.Number(row.Depth)).Append(FIELD)
                // PATH_LENGTH is far above any real path, because the path identifies the row.
                // A truncated path could make two different nodes look like the same node.
                .AppendLine(Inline.Value(row.Path, PATH_LENGTH));
        }

        return text.ToString();
    }

    public static string Traces(ImmutableArray<TraceListEntry> entries)
    {
        var text = new StringBuilder();

        text.AppendLine("# one line per trace, tab separated. Lines starting # are notes.");

        AppendHeader(text, "id", "start", "durationMs", "spans", "status", "rootSpanName");

        foreach (var entry in entries)
        {
            text.Append(entry.Id).Append(FIELD)
                .Append(Units.Timestamp(entry.Start)).Append(FIELD)
                .Append(Units.Milliseconds(entry.DurationMs)).Append(FIELD)
                .Append(Units.Number(entry.SpanCount)).Append(FIELD)
                .Append(entry.HasError ? "ERROR" : "OK").Append(FIELD);

            if (Inline.Value(entry.RootSpanName, VALUE_LENGTH) is { Length: > 0 } rootSpanName)
            {
                text.Append(rootSpanName);
            }
            else
            {
                // The root span has not arrived yet.
                // The field gets the usual NONE marker rather than words, because a program reads this column.
                text.Append(NONE);
            }

            text.AppendLine();
        }

        if (entries.IsEmpty)
        {
            text.AppendLine("# no traces matched.");
        }

        return text.ToString();
    }

    public static string SearchResults(
        ImmutableArray<SpanSearchResult> results,
        int total,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        var text = new StringBuilder();

        text.AppendLine("# one line per matching span, tab separated. Lines starting # are notes.");

        AppendHeader(
            text,
            "traceId", "spanId", "start", "durationMs", "kind", "status", "name", "attributes"
        );

        AppendCommonAttributes(text, attributes, selector, render, "matches");

        foreach (var result in results)
        {
            var span = result.Span;

            text.Append(result.TraceId).Append(FIELD)
                .Append(span.Id).Append(FIELD)
                .Append(Units.Timestamp(span.StartTime)).Append(FIELD)
                .Append(Units.Milliseconds(span.Duration.TotalMilliseconds)).Append(FIELD)
                .Append(span.Kind).Append(FIELD)
                .Append(Status(span.StatusCode)).Append(FIELD)
                .Append(Inline.Value(span.Name, VALUE_LENGTH)).Append(FIELD);

            AppendAttributeField(text, span, attributes, selector, render);

            text.AppendLine();
        }

        if (render.IncludeAttributes && selector.Explain() is { } explanation)
        {
            text.Append("# ").AppendLine(explanation);
        }

        TraceViews.AppendMatchCount(text, results.Length, total, "# ");

        return text.ToString();
    }

    private static void AppendHeader(StringBuilder text, params string[] columns)
    {
        text.Append('#').AppendJoin(FIELD, columns).AppendLine();
    }

    /// <summary>
    /// Prints the attributes that every span in the set shares, once, in a comment line above the rows.
    /// </summary>
    /// <remarks>
    /// These attributes are left off every row.
    /// The text tree leaves them to the trace summary, which a reader sees first.
    /// A caller that greps this output has no summary.
    /// Without this line, a search for <c>service.name=checkout</c> would find nothing in a trace
    /// where every span carries that attribute.
    /// The line uses the same <c>key=value</c> shape as the attributes field, so the same parsing reads both.
    /// </remarks>
    /// <param name="noun">The word for the rows, such as "spans" in a tree or "matches" in a search.</param>
    private static void AppendCommonAttributes(
        StringBuilder text,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render,
        string noun
    )
    {
        if (!render.IncludeAttributes || attributes.Common.IsEmpty)
        {
            return;
        }

        var included = attributes.Common
            .Where(pair => selector.Includes(pair.Key))
            .ToArray();

        if (included.Length is 0)
        {
            return;
        }

        text.Append("# identical on all ").Append(Units.Count(attributes.SpanCount))
            .Append(' ').Append(noun).Append(", so left off every line below: ");

        var written = 0;

        foreach (var (key, value) in included)
        {
            AppendPair(text, ref written, key, value?.ToString(), VALUE_LENGTH);
        }

        text.AppendLine();
    }

    private static void AppendSpanLine(
        StringBuilder text,
        TreeSpan span,
        int depth,
        SpanIdShortener ids,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        var node = span.Node;

        text.Append(Units.Milliseconds(span.OffsetMs)).Append(FIELD)
            .Append(Units.Milliseconds(node.DurationMs)).Append(FIELD)
            .Append(Units.Milliseconds(node.SelfTimeMs)).Append(FIELD)
            .Append(Units.Number(depth)).Append(FIELD)
            .Append(ids.Shorten(node.Span.Id)).Append(FIELD);

        AppendParent(text, node, ids);

        text.Append(FIELD)
            .Append(node.Span.Kind).Append(FIELD)
            .Append(Status(node.Span.StatusCode)).Append(FIELD)
            .Append(Inline.Value(node.Span.Name, VALUE_LENGTH)).Append(FIELD);

        AppendAttributeField(text, node.Span, attributes, selector, render);

        text.AppendLine();
    }

    /// <summary>
    /// Appends the parent field, which holds the parent id.
    /// When the parent never arrived, the field holds <c>orphan:</c> and the whole parent id.
    /// </summary>
    /// <remarks>
    /// An orphan is rendered at depth 0 like a real root.
    /// Without the marker, a partially collected trace would read as one with many top-level spans.
    /// An orphan's parent id is left whole, because shortened ids are unique only among the spans that are present.
    /// </remarks>
    private static void AppendParent(StringBuilder text, SpanNode node, SpanIdShortener ids)
    {
        if (node.Span.ParentSpanId is not { Length: > 0 } parentId)
        {
            text.Append(NONE);
        }
        else if (node.IsOrphan)
        {
            text.Append("orphan:").Append(parentId);
        }
        else
        {
            text.Append(ids.Shorten(parentId));
        }
    }

    private static string Status(StatusCode status) =>
        status switch
        {
            StatusCode.Error => "ERROR",
            StatusCode.Ok => "OK",
            _ => "UNSET",
        };

    private static void AppendAttributeField(
        StringBuilder text,
        SpanData span,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        var written = 0;

        // The status message goes first in the attributes field rather than in a column of its own,
        // because few spans have one and the column would be empty on almost every row.
        if (!string.IsNullOrEmpty(span.StatusMessage))
        {
            AppendPair(text, ref written, "status.message", span.StatusMessage, VALUE_LENGTH);
        }

        if (render.IncludeAttributes)
        {
            foreach (var (key, value) in attributes.Varying(span))
            {
                if (selector.Includes(key))
                {
                    AppendPair(text, ref written, key, value?.ToString(), VALUE_LENGTH);
                }
            }
        }

        if (render.IncludeEvents)
        {
            foreach (var spanEvent in span.Events)
            {
                if (spanEvent.Attributes.Count is 0)
                {
                    AppendPair(text, ref written, "event", spanEvent.Name, VALUE_LENGTH);

                    continue;
                }

                // Each key is event.<name>.<key>, even where that repeats, as in event.exception.exception.type.
                // Dropping the repeat would make keys collide.
                // For example, an exception event can hold both `message` and `exception.message`,
                // and both would become event.exception.message.
                foreach (var (key, value) in spanEvent.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    AppendPair(
                        text,
                        ref written,
                        "event." + spanEvent.Name + "." + key,
                        value?.ToString(),
                        EVENT_VALUE_LENGTH
                    );
                }
            }
        }

        if (written is 0)
        {
            text.Append(NONE);
        }
    }

    private static void AppendPair(
        StringBuilder text,
        ref int written,
        string key,
        string? value,
        int length
    )
    {
        if (written > 0)
        {
            text.Append(' ');
        }

        written++;

        text.Append(key).Append('=').Append(Inline.Value(value, length));
    }

    /// <param name="selector">
    /// Null when attributes are switched off, so no note about left out attributes is needed.
    /// </param>
    private static void AppendFooter(
        StringBuilder text,
        TreeViewResult result,
        AttributeSelector? selector,
        int orphans,
        int statusMessages,
        bool includeEvents
    )
    {
        if (selector?.Explain() is { } explanation)
        {
            text.Append("# ").AppendLine(explanation);
        }

        if (orphans > 0)
        {
            text.Append(FormattableString.Invariant(
                $"# {orphans} span(s) name a parent that never arrived; their parent field reads orphan:<id>."
            )).AppendLine();
        }

        if (statusMessages > 0)
        {
            text.AppendLine("# status messages are in the attributes field, as status.message=<message>.");
        }

        if (includeEvents)
        {
            text.AppendLine(
                "# span events are in the attributes field too, as event.<eventName>.<attributeKey>=<value>."
            );
        }

        if (result.HiddenSpanCount > 0)
        {
            text.Append(FormattableString.Invariant(
                $"# {result.HiddenSpanCount} span(s) worth {Units.Duration(result.HiddenDurationMs)} hidden by HiddenSpanNames/HiddenSpanIds."
            )).AppendLine();
        }

        if (result.UnrenderedByDepth > 0)
        {
            text.Append(FormattableString.Invariant(
                $"# {result.UnrenderedByDepth} span(s) not shown, past the depth limit. Raise it with maxSpanDepth, or start lower with startAtSpanId."
            )).AppendLine();
        }
    }
}

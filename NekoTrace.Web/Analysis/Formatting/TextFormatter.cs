namespace NekoTrace.Web.Analysis.Formatting;

using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;
using System.Text;

/// <summary>
/// Renders views as text, which is the default rendering.
/// Trees are indented, with one line per node.
/// </summary>
/// <remarks>
/// Text is the default because it takes far fewer tokens than nested JSON for the same structure.
/// Callers that want to process the output themselves can ask for JSON or for <see cref="FlatFormatter"/>'s rendering.
/// </remarks>
internal static class TextFormatter
{
    private const string INDENT = "  ";

    public static string Summary(TraceSummary summary)
    {
        var text = new StringBuilder();

        text.Append("trace ").Append(summary.TraceId);

        if (summary.RootSpanName is { } rootName)
        {
            text.Append(" \"").Append(rootName).Append('"');
        }

        text.Append("  ").Append(Units.Timestamp(summary.Start))
            .Append("  ").Append(Units.Duration(summary.DurationMs))
            .Append("  ").Append(Units.Count(summary.SpanCount)).Append(" spans")
            .Append("  ").Append(Units.Count(summary.DistinctSpanNames)).Append(" names")
            .AppendLine();

        if (!summary.Services.IsEmpty)
        {
            text.Append("services: ").AppendJoin(", ", summary.Services).AppendLine();
        }

        if (summary.ForestTopCount > 1)
        {
            text.Append(FormattableString.Invariant(
                $"forest: {summary.ForestTopCount} tops, {summary.OrphanCount} of them spans whose parent never arrived"
            )).AppendLine();
        }

        if (summary.CycleCount > 0)
        {
            text.Append(FormattableString.Invariant(
                $"malformed: {summary.CycleCount} span(s) were in a parent cycle and have been treated as tops"
            )).AppendLine();
        }

        AppendErrors(text, summary);
        AppendTimeByName(text, summary);
        AppendOutliers(text, summary);
        AppendShape(text, summary);
        AppendGaps(text, summary);
        AppendCommonAttributes(text, summary);

        return text.ToString();
    }

    public static string Profile(ImmutableArray<ProfileNode> roots, int minimumSamplesForSpread)
    {
        var text = new StringBuilder();

        text.AppendLine("# total self n=spans  name       (total and self are summed over the merged spans)");

        // An explicit stack rather than recursion, because a trace can be any depth and recursion could overflow.
        var stack = new Stack<(ProfileNode Node, int Depth)>();

        for (var index = roots.Length - 1; index >= 0; index--)
        {
            stack.Push((roots[index], 0));
        }

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();

            for (var index = 0; index < depth; index++)
            {
                text.Append(INDENT);
            }

            text.Append(Units.Duration(node.Durations.TotalMs))
                .Append(' ').Append(Units.Duration(node.SelfMs))
                .Append(" n=").Append(Units.Count(node.Count))
                .Append("  ").Append(node.Name);

            AppendSpread(text, node.Durations, minimumSamplesForSpread);

            if (node.ErrorCount > 0)
            {
                text.Append(FormattableString.Invariant($" errors={node.ErrorCount}"));
            }

            if (node.DistinctChildShapes > 1)
            {
                text.Append(FormattableString.Invariant($" shapes={node.DistinctChildShapes}"));
            }

            text.AppendLine();

            for (var index = node.Children.Length - 1; index >= 0; index--)
            {
                stack.Push((node.Children[index], depth + 1));
            }
        }

        return text.ToString();
    }

    public static string Tree(
        TreeViewResult result,
        SpanIdShortener ids,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render,
        int minimumSamplesForSpread
    )
    {
        var text = new StringBuilder();

        text.AppendLine("# offset duration [id] name — a ×N line is many sibling spans merged, not one span");

        var stack = new Stack<(TreeNode Node, int Depth)>();

        for (var index = result.Roots.Length - 1; index >= 0; index--)
        {
            stack.Push((result.Roots[index], 0));
        }

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();

            Indent(text, depth);

            switch (node)
            {
                case TreeGroup group:
                    AppendGroup(text, group, ids, depth, minimumSamplesForSpread);

                    break;

                case TreeSpan span:
                    AppendSpanLine(text, span, ids, attributes, selector, render);

                    for (var index = span.Children.Length - 1; index >= 0; index--)
                    {
                        stack.Push((span.Children[index], depth + 1));
                    }

                    break;

                default:
                    break;
            }
        }

        AppendTreeFooter(text, result, render.IncludeAttributes ? selector : null);

        return text.ToString();
    }

    /// <summary>
    /// Renders one span in full, with its attributes, events and links.
    /// It is used for the error samples in the trace summary and for the single span endpoint.
    /// </summary>
    /// <param name="hoisted">
    /// When given, the attributes in its <see cref="AttributeSummary.Common"/> block are left out,
    /// because the trace summary already lists them once.
    /// Null renders every attribute, for the single span endpoint.
    /// </param>
    public static string SpanDetail(SpanData span, AttributeSummary? hoisted = null)
    {
        var text = new StringBuilder();

        text.Append(span.Name).Append("  ").Append(span.Id)
            .Append("  ").Append(Units.Timestamp(span.StartTime))
            .Append("  ").Append(Units.Duration((span.EndTime - span.StartTime).TotalMilliseconds))
            .Append("  kind=").Append(span.Kind)
            .Append("  status=").Append(span.StatusCode)
            .AppendLine();

        if (!string.IsNullOrEmpty(span.StatusMessage))
        {
            text.Append(INDENT).Append("message: ").Append(span.StatusMessage).AppendLine();
        }

        if (span.ParentSpanId is { } parentId)
        {
            text.Append(INDENT).Append("parent: ").Append(parentId).AppendLine();
        }

        if (!string.IsNullOrEmpty(span.TraceState))
        {
            text.Append(INDENT).Append("trace state: ").Append(span.TraceState).AppendLine();
        }

        var attributes = hoisted is null
            ? span.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            : hoisted.Varying(span);

        foreach (var (key, value) in attributes)
        {
            text.Append(INDENT).Append(key).Append('=').Append(value).AppendLine();
        }

        foreach (var spanEvent in span.Events)
        {
            text.Append(INDENT).Append("event ").Append(spanEvent.Name)
                .Append(" @ ").Append(Units.Timestamp(spanEvent.Time))
                .AppendLine();

            foreach (var (key, value) in spanEvent.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                text.Append(INDENT).Append(INDENT).Append(key).Append('=').Append(value).AppendLine();
            }
        }

        foreach (var link in span.Links)
        {
            text.Append(INDENT).Append("link trace=").Append(link.TraceId ?? "(not recorded)")
                .Append(" span=").Append(link.SpanId ?? "(not recorded)")
                .AppendLine();

            foreach (var (key, value) in link.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                text.Append(INDENT).Append(INDENT).Append(key).Append('=').Append(value).AppendLine();
            }
        }

        return text.ToString();
    }

    private static void AppendErrors(StringBuilder text, TraceSummary summary)
    {
        if (summary.ErrorSpanCount is 0 && summary.HandledExceptionCount is 0)
        {
            text.AppendLine().AppendLine("errors: none");

            return;
        }

        text.AppendLine();
        text.Append(FormattableString.Invariant(
            $"errors: {summary.ErrorSpanCount} span(s) in {summary.ErrorClasses.Length} class(es)"
        )).AppendLine();

        foreach (var errorClass in summary.ErrorClasses)
        {
            text.Append(INDENT)
                .Append(Units.Count(errorClass.Count)).Append(" × ").Append(errorClass.SpanName);

            if (errorClass.ErrorType is { } errorType)
            {
                text.Append("  type=").Append(errorType);
            }

            if (errorClass.HttpStatusCode is { } statusCode)
            {
                text.Append("  http=").Append(statusCode);
            }

            if (!string.IsNullOrEmpty(errorClass.Message))
            {
                text.Append("  \"").Append(Inline.Value(errorClass.Message, 160)).Append('"');
            }

            text.AppendLine();
        }

        if (summary.HandledExceptionCount > 0)
        {
            text.Append(FormattableString.Invariant(
                $"handled exceptions: {summary.HandledExceptionCount} span(s) carry an exception event but are not marked failed"
            )).AppendLine();
        }
    }

    private static void AppendTimeByName(StringBuilder text, TraceSummary summary)
    {
        if (summary.TimeByName.IsEmpty)
        {
            return;
        }

        text.AppendLine();
        text.Append("self time by name (share of the ")
            .Append(Units.Duration(summary.DurationMs))
            .AppendLine(" the trace took):");

        foreach (var cost in summary.TimeByName)
        {
            text.Append(INDENT)
                .Append(Units.Duration(cost.SelfMs))
                .Append("  ").Append(Units.Percent(cost.SelfPercent))
                .Append("  n=").Append(Units.Count(cost.Durations.Count))
                .Append("  ").Append(cost.Name);

            if (cost.ErrorCount > 0)
            {
                text.Append(FormattableString.Invariant($"  errors={cost.ErrorCount}"));
            }

            text.AppendLine();
        }
    }

    private static void AppendOutliers(StringBuilder text, TraceSummary summary)
    {
        if (summary.Outliers.IsEmpty)
        {
            return;
        }

        text.AppendLine();
        text.AppendLine("outliers — names whose worst self time sits well above their typical one:");

        foreach (var cost in summary.Outliers)
        {
            text.Append(INDENT).Append(cost.Name)
                .Append("  n=").Append(Units.Count(cost.SelfDurations.Count))
                .Append("  self p50=").Append(Units.Duration(cost.SelfDurations.MedianMs))
                .Append(" p95=").Append(Units.Duration(cost.SelfDurations.P95Ms))
                .Append(" max=").Append(Units.Duration(cost.SelfDurations.MaxMs))
                .Append(FormattableString.Invariant($" ({Math.Round(cost.SelfDurations.TailRatio)}× p50)"))
                .Append("  slowest=").Append(cost.SlowestSpanId)
                .AppendLine();
        }
    }

    private static void AppendShape(StringBuilder text, TraceSummary summary)
    {
        text.AppendLine();
        text.Append(FormattableString.Invariant($"shape: depth {summary.MaxDepth}"));

        if (summary.WidestFanOutName is { } widestName)
        {
            text.Append(FormattableString.Invariant(
                $", widest fan out {summary.WidestFanOut} children of {widestName} ({summary.WidestFanOutSpanId})"
            ));
        }

        text.AppendLine();

        if (!summary.RecursiveNames.IsEmpty)
        {
            text.Append("recursion (names appearing twice on one path): ")
                .AppendJoin(", ", summary.RecursiveNames)
                .AppendLine();
        }
    }

    private static void AppendGaps(StringBuilder text, TraceSummary summary)
    {
        if (summary.Gaps.IsEmpty)
        {
            return;
        }

        text.AppendLine();
        text.AppendLine("dead time — nothing at all was running:");

        foreach (var gap in summary.Gaps)
        {
            text.Append(INDENT)
                .Append(Units.Duration(gap.DurationMs))
                .Append(" at ").Append(Units.Offset(gap.StartMs))
                .AppendLine();
        }
    }

    private static void AppendCommonAttributes(StringBuilder text, TraceSummary summary)
    {
        if (summary.Attributes.Common.IsEmpty)
        {
            return;
        }

        text.AppendLine();
        text.Append("attributes identical on all ").Append(Units.Count(summary.SpanCount))
            .AppendLine(" spans (omitted everywhere else):");

        foreach (var (key, value) in summary.Attributes.Common)
        {
            text.Append(INDENT).Append(key).Append('=').Append(value).AppendLine();
        }
    }

    private static void AppendGroup(
        StringBuilder text,
        TreeGroup group,
        SpanIdShortener ids,
        int baseDepth,
        int minimumSamplesForSpread
    )
    {
        var merged = group.Merged;

        text.Append(Units.Offset(group.OffsetMs))
            .Append("  ×").Append(Units.Count(merged.Count)).Append(' ').Append(merged.Name)
            .Append("  total=").Append(Units.Duration(merged.Durations.TotalMs))
            .Append(" self=").Append(Units.Duration(merged.SelfMs));

        AppendSpread(text, merged.Durations, minimumSamplesForSpread);

        text.Append(" slowest=").Append(ids.Shorten(merged.SlowestSpanId));

        if (merged.ErrorCount > 0)
        {
            text.Append(FormattableString.Invariant($" errors={merged.ErrorCount}"));
        }

        if (merged.DistinctChildShapes > 1)
        {
            text.Append(FormattableString.Invariant(
                $" shapes={merged.DistinctChildShapes} (members differ; expand to see them)"
            ));
        }

        text.AppendLine();

        // Prints the merged subtree indented under the group, so a collapsed branch still shows what it contained.
        var stack = new Stack<(ProfileNode Node, int Depth)>();

        for (var index = merged.Children.Length - 1; index >= 0; index--)
        {
            stack.Push((merged.Children[index], 1));
        }

        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();

            // The indent adds the group's own depth to the depth within the group.
            // Otherwise the merged subtree would not sit under the group and would read as its sibling.
            Indent(text, baseDepth + depth);

            text.Append('×').Append(Units.Count(node.Count)).Append(' ').Append(node.Name)
                .Append("  total=").Append(Units.Duration(node.Durations.TotalMs))
                .Append(" self=").Append(Units.Duration(node.SelfMs));

            if (node.ErrorCount > 0)
            {
                text.Append(FormattableString.Invariant($" errors={node.ErrorCount}"));
            }

            text.AppendLine();

            for (var index = node.Children.Length - 1; index >= 0; index--)
            {
                stack.Push((node.Children[index], depth + 1));
            }
        }
    }

    private static void AppendSpanLine(
        StringBuilder text,
        TreeSpan span,
        SpanIdShortener ids,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        var node = span.Node;

        text.Append(Units.Offset(span.OffsetMs))
            .Append("  ").Append(Units.Duration(node.DurationMs));

        if (node.SelfTimeMs < node.DurationMs)
        {
            text.Append(" self=").Append(Units.Duration(node.SelfTimeMs));
        }

        text.Append("  ").Append(node.Span.Name)
            .Append("  [").Append(ids.Shorten(node.Span.Id)).Append(']');

        if (node.HasError)
        {
            text.Append(" ERROR");

            if (!string.IsNullOrEmpty(node.Span.StatusMessage))
            {
                text.Append(" \"").Append(Inline.Value(node.Span.StatusMessage, 160)).Append('"');
            }
        }

        AppendAttributes(text, node.Span, attributes, selector, render);

        if (node.IsOrphan)
        {
            text.Append("  (parent ").Append(node.Span.ParentSpanId).Append(" was never received)");
        }

        if (span.UnrenderedDescendants > 0)
        {
            text.Append(FormattableString.Invariant(
                $"  … {span.UnrenderedDescendants} descendant(s) below the depth limit"
            ));
        }

        text.AppendLine();

        if (render.IncludeEvents)
        {
            foreach (var spanEvent in node.Span.Events)
            {
                text.Append(INDENT).Append("event ").Append(spanEvent.Name);

                foreach (var (key, value) in spanEvent.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    text.Append(' ').Append(key).Append('=').Append(Inline.Value(value?.ToString(), 400));
                }

                text.AppendLine();
            }
        }
    }

    /// <summary>
    /// Appends one span's varying attributes to the span's line, as space separated <c>key=value</c> pairs.
    /// </summary>
    /// <remarks>
    /// The tree and the span search both use this method, so they agree on which keys a span shows.
    /// Keys that <paramref name="attributes"/> hoisted are left out.
    /// <paramref name="selector"/> then drops the keys it excludes.
    /// </remarks>
    public static void AppendAttributes(
        StringBuilder text,
        SpanData span,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        if (!render.IncludeAttributes)
        {
            return;
        }

        foreach (var (key, value) in attributes.Varying(span))
        {
            if (selector.Includes(key))
            {
                text.Append(' ').Append(key).Append('=').Append(Inline.Value(value?.ToString(), 200));
            }
        }
    }

    /// <summary>
    /// Prints the attributes that every match of a span search shares, once, above the matches.
    /// </summary>
    /// <remarks>
    /// The tree has no such block, because a reader of a tree reads the trace summary first and the summary has it.
    /// A span search can cover several traces, so no one trace summary covers it.
    /// Without the block, a reader would have to check span by span whether a key such as
    /// <c>service.name</c> is the same on all of them.
    /// </remarks>
    public static void AppendCommonAttributes(
        StringBuilder text,
        AttributeSummary attributes,
        AttributeSelector selector,
        SpanRenderOptions render
    )
    {
        if (!render.IncludeAttributes)
        {
            return;
        }

        var included = attributes.Common.Where(pair => selector.Includes(pair.Key)).ToArray();

        if (included.Length is 0)
        {
            return;
        }

        text.Append("attributes identical on all ").Append(Units.Count(attributes.SpanCount))
            .AppendLine(" matches, so left off the lines below:");

        foreach (var (key, value) in included)
        {
            text.Append(INDENT).Append(key).Append('=').Append(Inline.Value(value?.ToString(), 200)).AppendLine();
        }
    }

    /// <param name="selector">
    /// Null when attributes are switched off, so no note about left out attributes is needed.
    /// </param>
    private static void AppendTreeFooter(
        StringBuilder text,
        TreeViewResult result,
        AttributeSelector? selector
    )
    {
        text.AppendLine();

        if (selector?.Explain() is { } explanation)
        {
            text.AppendLine(explanation);
        }

        if (result.CollapsedGroupCount > 0)
        {
            text.Append(FormattableString.Invariant(
                $"{result.CollapsedSpanCount} span(s) merged into {result.CollapsedGroupCount} ×N group(s). Expand one with expand=<name>, or collapse=0 for every span."
            )).AppendLine();
        }

        if (result.HiddenSpanCount > 0)
        {
            text.Append(FormattableString.Invariant(
                $"{result.HiddenSpanCount} span(s) worth {Units.Duration(result.HiddenDurationMs)} hidden by HiddenSpanNames/HiddenSpanIds."
            )).AppendLine();
        }

        if (result.UnrenderedByDepth > 0)
        {
            text.Append(FormattableString.Invariant(
                $"{result.UnrenderedByDepth} span(s) not shown, past the depth limit. Raise it with depth=, or start lower with rootSpanId=."
            )).AppendLine();
        }
    }

    /// <summary>
    /// Appends p50, p95 and max, but only when there are at least <paramref name="minimumSamples"/> durations.
    /// With fewer samples, the percentiles say little more than the minimum and maximum.
    /// </summary>
    private static void AppendSpread(StringBuilder text, DurationStatistics durations, int minimumSamples)
    {
        if (durations.Count < minimumSamples)
        {
            return;
        }

        text.Append(" p50=").Append(Units.Duration(durations.MedianMs))
            .Append(" p95=").Append(Units.Duration(durations.P95Ms))
            .Append(" max=").Append(Units.Duration(durations.MaxMs));
    }

    private static void Indent(StringBuilder text, int depth)
    {
        for (var index = 0; index < depth; index++)
        {
            text.Append(INDENT);
        }
    }

}

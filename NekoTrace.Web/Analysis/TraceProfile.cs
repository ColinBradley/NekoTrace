namespace NekoTrace.Web.Analysis;

using NekoTrace.Web.Analysis.Queries;
using NekoTrace.Web.Analysis.Results;
using System.Collections.Immutable;

/// <summary>
/// The aggregated call tree.
/// Siblings that share a name are merged into one node, and so are their subtrees, at every level.
/// </summary>
/// <remarks>
/// The profile grows with the number of distinct call paths, not with the number of spans,
/// so it stays readable for a very large trace.
/// </remarks>
internal static class TraceProfile
{
    /// <summary>The separator that joins names into a <see cref="ProfileRow.Path"/>.</summary>
    /// <remarks>
    /// <c>;</c> is the separator of Brendan Gregg's collapsed-stack format,
    /// so the path column can feed a flame graph directly.
    /// Don't use <c>/</c>, because it appears in every Orleans grain name.
    /// </remarks>
    private const char PATH_SEPARATOR = ';';

    public static ImmutableArray<ProfileNode> Build(SpanTree tree) => Build(tree.Roots);

    /// <param name="include">
    /// A filter applied to every span before it is merged.
    /// A caller that hides spans elsewhere must pass the same predicate here,
    /// otherwise a hidden span reappears inside a collapsed group.
    /// </param>
    public static ImmutableArray<ProfileNode> Build(
        IEnumerable<SpanNode> roots,
        Func<SpanNode, bool>? include = null
    )
    {
        // Builds a tree of levels breadth first, then converts it bottom up by walking the levels in reverse.
        // Both walks are iterative, because nesting depth is whatever was collected (see SpanTree).
        var rootLevels = GroupByName(roots, include);
        var levels = new List<Level>(rootLevels);
        var queue = new Queue<Level>(rootLevels);

        while (queue.Count > 0)
        {
            var level = queue.Dequeue();

            foreach (var child in GroupByName(level.Members.SelectMany(member => member.Children), include))
            {
                level.Children.Add(child);
                levels.Add(child);
                queue.Enqueue(child);
            }
        }

        // Breadth first order puts every parent before its children.
        // In reverse, every child comes before its parent, so each child's node exists when its parent is built.
        var built = new Dictionary<Level, ProfileNode>();

        for (var index = levels.Count - 1; index >= 0; index--)
        {
            var level = levels[index];

            built.Add(level, level.ToNode([.. level.Children.Select(child => built[child])]));
        }

        return [.. rootLevels.Select(level => built[level]).OrderByDescending(node => node.Durations.TotalMs)];
    }

    private static List<Level> GroupByName(IEnumerable<SpanNode> nodes, Func<SpanNode, bool>? include)
    {
        var byName = new Dictionary<string, Level>(StringComparer.Ordinal);
        var ordered = new List<Level>();

        foreach (var node in nodes)
        {
            if (include is not null && !include(node))
            {
                continue;
            }

            if (!byName.TryGetValue(node.Span.Name, out var level))
            {
                byName[node.Span.Name] = level = new Level(node.Span.Name);
                ordered.Add(level);
            }

            level.Members.Add(node);
        }

        return ordered;
    }

    /// <summary>
    /// The spans that merge into one <see cref="ProfileNode"/>, collected while the tree is assembled.
    /// Levels are compared by reference throughout.
    /// </summary>
    private sealed class Level
    {
        public Level(string name)
        {
            this.Name = name;
        }

        public string Name { get; }

        public List<SpanNode> Members { get; } = [];

        public List<Level> Children { get; } = [];

        public ProfileNode ToNode(ImmutableArray<ProfileNode> children)
        {
            var durations = new List<double>(this.Members.Count);
            var selfMs = 0d;
            var errorCount = 0;
            var slowest = this.Members[0];
            var childShapes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var member in this.Members)
            {
                durations.Add(member.DurationMs);
                selfMs += member.SelfTimeMs;

                if (member.HasError)
                {
                    errorCount++;
                }

                if (member.DurationMs > slowest.DurationMs)
                {
                    slowest = member;
                }

                // The child names are sorted, so two members that called the same things in a different order
                // have the same shape.
                // DistinctChildShapes reports when members with different shapes were merged.
                childShapes.Add(
                    string.Join(
                        '\n',
                        member.Children.Select(child => child.Span.Name).Order(StringComparer.Ordinal)
                    )
                );
            }

            return new ProfileNode()
            {
                Name = this.Name,
                Durations = DurationStatistics.From(durations),
                SelfMs = selfMs,
                ErrorCount = errorCount,
                SlowestSpanId = slowest.Span.Id,
                DistinctChildShapes = childShapes.Count,
                Children = [.. children.OrderByDescending(child => child.Durations.TotalMs)],
            };
        }
    }

    /// <summary>
    /// Flattens the profile into a depth first list of rows.
    /// Each row carries the path of names from its root.
    /// </summary>
    /// <remarks>
    /// The rows are the JSON model of a profile,
    /// because serialising a nested tree runs into the serialiser's depth limit (see <see cref="ProfileRow"/>).
    /// <see cref="Formatting.FlatFormatter.Profile"/> renders the same rows,
    /// so the flat output and the JSON model always contain the same profile.
    /// </remarks>
    public static ImmutableArray<ProfileRow> Flatten(ImmutableArray<ProfileNode> roots)
    {
        var rows = ImmutableArray.CreateBuilder<ProfileRow>();
        var stack = new Stack<(ProfileNode Node, int Depth, string Path)>();

        for (var index = roots.Length - 1; index >= 0; index--)
        {
            stack.Push((roots[index], 0, roots[index].Name));
        }

        while (stack.Count > 0)
        {
            var (node, depth, path) = stack.Pop();

            rows.Add(
                new ProfileRow()
                {
                    Path = path,
                    Depth = depth,
                    Name = node.Name,
                    Count = node.Count,
                    TotalMs = node.Durations.TotalMs,
                    SelfMs = node.SelfMs,
                    MedianMs = node.Durations.MedianMs,
                    P95Ms = node.Durations.P95Ms,
                    MaxMs = node.Durations.MaxMs,
                    ErrorCount = node.ErrorCount,
                    DistinctChildShapes = node.DistinctChildShapes,
                    SlowestSpanId = node.SlowestSpanId,
                }
            );

            for (var index = node.Children.Length - 1; index >= 0; index--)
            {
                stack.Push((node.Children[index], depth + 1, path + PATH_SEPARATOR + node.Children[index].Name));
            }
        }

        return rows.ToImmutable();
    }
}

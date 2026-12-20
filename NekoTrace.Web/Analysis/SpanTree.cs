namespace NekoTrace.Web.Analysis;

using NekoTrace.Web.Analysis.Queries;
using NekoTrace.Web.Analysis.Results;
using NekoTrace.Web.Repositories.Traces;
using System.Collections.Immutable;

/// <summary>
/// The parent/child structure of a trace.
/// Nothing in <c>Repositories/</c> holds this structure, because spans arrive flat and keep only their parent's id.
/// </summary>
/// <remarks>
/// Every walk here uses an explicit stack, not recursion.
/// The depth of a trace is whatever was collected,
/// so recursion could let a deeply nested trace overflow the stack of a request thread.
/// </remarks>
internal sealed class SpanTree
{
    private readonly ImmutableDictionary<string, SpanNode> mNodesById;

    private SpanTree(
        ImmutableDictionary<string, SpanNode> nodesById,
        ImmutableArray<SpanNode> roots,
        int orphanCount,
        int cycleCount,
        int maxDepth
    )
    {
        mNodesById = nodesById;
        this.Roots = roots;
        this.OrphanCount = orphanCount;
        this.CycleCount = cycleCount;
        this.MaxDepth = maxDepth;
    }

    /// <summary>
    /// The forest tops, earliest start first.
    /// A trace often has more than one, because every orphan is a forest top (see <see cref="OrphanCount"/>).
    /// </summary>
    public ImmutableArray<SpanNode> Roots { get; }

    /// <summary>The number of spans that named a parent which never arrived.</summary>
    public int OrphanCount { get; }

    /// <summary>
    /// The number of spans promoted to forest tops because a parent cycle left them unreachable.
    /// SDKs never produce a parent cycle, so a non-zero count means a hand-edited or corrupted file.
    /// Promoting these spans keeps every walk of the tree finite without dropping any span.
    /// </summary>
    public int CycleCount { get; }

    /// <summary>Deepest nesting reached, counting a forest top as zero.</summary>
    public int MaxDepth { get; }

    public int Count => mNodesById.Count;

    public SpanNode? TryGetNode(string spanId) =>
        mNodesById.TryGetValue(spanId, out var node) ? node : null;

    public static SpanTree Build(IEnumerable<SpanData> spans)
    {
        var nodesById = ImmutableDictionary.CreateBuilder<string, SpanNode>(StringComparer.Ordinal);
        foreach (var span in spans)
        {
            // A repeated span id keeps the first span, the same as TraceItem.AddSpanCore.
            // TraceItem already drops repeats, but spans from files and test fixtures can still repeat an id.
            if (!nodesById.ContainsKey(span.Id))
            {
                nodesById.Add(span.Id, new SpanNode(span));
            }
        }

        var nodes = nodesById.ToImmutable();

        var roots = new List<SpanNode>();
        var childrenByParentId = new Dictionary<string, List<SpanNode>>(StringComparer.Ordinal);
        var orphanCount = 0;

        foreach (var node in nodes.Values)
        {
            var parentId = node.Span.ParentSpanId;

            if (string.IsNullOrEmpty(parentId))
            {
                roots.Add(node);
                continue;
            }

            if (!nodes.TryGetValue(parentId, out var parent))
            {
                node.IsOrphan = true;
                orphanCount++;
                roots.Add(node);
                continue;
            }

            node.Parent = parent;

            if (!childrenByParentId.TryGetValue(parentId, out var siblings))
            {
                childrenByParentId[parentId] = siblings = [];
            }

            siblings.Add(node);
        }

        foreach (var (parentId, siblings) in childrenByParentId)
        {
            siblings.Sort(CompareByStart);
            nodes[parentId].Children = [.. siblings];
        }

        roots.Sort(CompareByStart);

        var (maxDepth, cycleCount) = AssignDepths(roots, nodes);

        return new SpanTree(nodes, [.. roots], orphanCount, cycleCount, maxDepth);
    }

    /// <summary>
    /// Enumerates every node depth first from each forest top, with siblings in start order.
    /// This is the order in which a tree view renders.
    /// </summary>
    public IEnumerable<SpanNode> EnumerateDepthFirst() => EnumerateDepthFirst(this.Roots);

    /// <summary>Enumerates <paramref name="from"/> and all of its descendants, depth first.</summary>
    public static IEnumerable<SpanNode> EnumerateDepthFirst(SpanNode from) => EnumerateDepthFirst([from]);

    private static IEnumerable<SpanNode> EnumerateDepthFirst(ImmutableArray<SpanNode> from)
    {
        var stack = new Stack<SpanNode>();

        for (var index = from.Length - 1; index >= 0; index--)
        {
            stack.Push(from[index]);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();

            yield return node;

            // Reversed so the earliest child comes off the stack first.
            for (var index = node.Children.Length - 1; index >= 0; index--)
            {
                stack.Push(node.Children[index]);
            }
        }
    }

    /// <summary>
    /// Sets <see cref="SpanNode.Depth"/> and <see cref="SpanNode.SelfTimeMs"/> on every node,
    /// walking from the forest tops.
    /// A node that the walk cannot reach is in or below a parent cycle.
    /// Each such node is detached from its parent and promoted to a forest top,
    /// because otherwise every later walk of the tree would run forever.
    /// SDKs never produce a parent cycle, but a hand-edited file can contain one.
    /// </summary>
    private static (int MaxDepth, int CycleCount) AssignDepths(
        List<SpanNode> roots,
        ImmutableDictionary<string, SpanNode> nodes
    )
    {
        var allNodes = nodes.Values.ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<SpanNode>();
        var maxDepth = 0;
        var cycleCount = 0;
        var nextRootIndex = 0;

        // The scan for stranded nodes only moves forward, which keeps it linear however many cycles there are.
        // A node the scan has passed stays visited, because nothing is ever removed from visited.
        var scanIndex = 0;

        while (true)
        {
            // Promoting a stranded node appends it to roots,
            // so each pass of this loop resumes at the first root that has not been walked yet.
            for (; nextRootIndex < roots.Count; nextRootIndex++)
            {
                stack.Push(roots[nextRootIndex]);

                while (stack.Count > 0)
                {
                    var node = stack.Pop();

                    // The visited check guards the traversal, not just the assignment below.
                    // A node in a cycle must never be expanded twice, otherwise this walk never ends.
                    if (!visited.Add(node.Span.Id))
                    {
                        continue;
                    }

                    node.Depth = node.Parent is null ? 0 : node.Parent.Depth + 1;
                    node.SelfTimeMs = ComputeSelfTime(node);

                    if (node.Depth > maxDepth)
                    {
                        maxDepth = node.Depth;
                    }

                    foreach (var child in node.Children)
                    {
                        stack.Push(child);
                    }
                }
            }

            while (scanIndex < allNodes.Length && visited.Contains(allNodes[scanIndex].Span.Id))
            {
                scanIndex++;
            }

            if (scanIndex == allNodes.Length)
            {
                return (maxDepth, cycleCount);
            }

            var stranded = allNodes[scanIndex];
            cycleCount++;

            // The stranded node is removed from its former parent's children as well as losing its Parent.
            // Walks follow the child lists, so clearing only Parent would leave the cycle in place.
            if (stranded.Parent is { } formerParent)
            {
                formerParent.Children = formerParent.Children.Remove(stranded);
                formerParent.SelfTimeMs = ComputeSelfTime(formerParent);
                stranded.Parent = null;
            }

            roots.Add(stranded);
        }
    }

    /// <summary>
    /// The node's duration minus the union of its child intervals.
    /// Each child interval is clamped to the parent's own window first.
    /// Clocks differ between services, so a child can be recorded as starting before its parent or ending after it.
    /// Without the clamp, the union could cover more time than the parent ran for.
    /// </summary>
    private static double ComputeSelfTime(SpanNode node)
    {
        var start = node.Span.StartTimeMs;
        var end = node.Span.EndTimeMs;
        var duration = end - start;

        if (node.Children.Length is 0 || duration <= 0)
        {
            return Math.Max(0, duration);
        }

        var covered = 0d;
        var cursor = start;

        // Children are chronological, so one pass with a high water mark is enough to union them.
        foreach (var child in node.Children)
        {
            var childStart = Math.Max(child.Span.StartTimeMs, start);
            var childEnd = Math.Min(child.Span.EndTimeMs, end);

            if (childEnd <= childStart || childEnd <= cursor)
            {
                continue;
            }

            covered += childEnd - Math.Max(childStart, cursor);
            cursor = childEnd;
        }

        return Math.Max(0, duration - covered);
    }

    private static int CompareByStart(SpanNode left, SpanNode right)
    {
        var byStart = left.Span.StartTimeMs.CompareTo(right.Span.StartTimeMs);

        // Ties are broken by id so that the same trace always renders in the same order.
        // Equal start times are common, because many SDKs take timestamps from a clock with millisecond resolution.
        return byStart is not 0
            ? byStart
            : string.CompareOrdinal(left.Span.Id, right.Span.Id);
    }
}

namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Exact, deterministic validation over the paths currently rendered by a <see cref="NodeGraph"/>.</summary>
internal static class GraphGeometryValidator
{
    private const float IndexCellSize = 128f;
    private const float BridgeTolerance = 1e-3f;

    internal static GraphGeometryMetrics Validate(NodeGraph graph)
    {
        var clock = Stopwatch.StartNew();
        var issues = new List<GraphGeometryIssue>();
        var nodes = graph.Nodes.Where(node => node.Visible).ToList();
        var visibleEdges = graph.Edges.Where(graph.EdgeEndpointsVisible).ToList();
        var contentIndex = new GraphSpatialIndex<int>(IndexCellSize);
        var obstacleIndex = new GraphSpatialIndex<int>(IndexCellSize);

        for (int i = 0; i < nodes.Count; i++)
        {
            contentIndex.Add(i, ContentBounds(nodes[i]));
            obstacleIndex.Add(i, nodes[i].ObstacleBounds);
        }

        int nodeOverlaps = ReportNodeOverlaps(nodes, contentIndex, ContentBounds, GraphGeometryIssueKind.NodeNode, issues);
        int footprintOverlaps = ReportNodeOverlaps(
            nodes,
            obstacleIndex,
            node => node.ObstacleBounds,
            GraphGeometryIssueKind.FootprintFootprint,
            issues
        );

        var rendered = new List<RenderedEdge>(visibleEdges.Count);
        int edgeNodeIntersections = 0;
        int bends = 0;
        float edgeLength = 0f;
        foreach (var edge in visibleEdges)
        {
            var path = graph.RenderedPathFor(edge);
            rendered.Add(new RenderedEdge(edge, path));
            bends += CountBends(graph.PathFor(edge));
            edgeLength += Length(path);
            edgeNodeIntersections += ReportEdgeNodeIntersections(edge, path, nodes, obstacleIndex, issues);
        }

        List<LogicalContact> contacts = FindContacts(rendered);

        var bridgeMarks = graph.BridgesForValidation;
        var usedBridgeMarks = new bool[bridgeMarks.Count];
        int unmarkedCrossings = 0;
        var pointContacts = contacts.Where(contact => contact.Kind != SegmentIntersectionKind.CollinearOverlap).ToList();
        var bridgeOwner = Enumerable.Repeat(-1, bridgeMarks.Count).ToArray();
        var contactBridge = Enumerable.Repeat(-1, pointContacts.Count).ToArray();

        bool AssignBridge(int contactIndex, bool[] visited)
        {
            var candidates = Enumerable
                .Range(0, bridgeMarks.Count)
                .Where(bridge => Matches(pointContacts[contactIndex], bridgeMarks[bridge]))
                .OrderBy(bridge => DistanceSquared(pointContacts[contactIndex].At, bridgeMarks[bridge].At))
                .ThenBy(bridge => bridge)
                .ToList();
            foreach (int bridge in candidates)
            {
                if (visited[bridge])
                    continue;
                visited[bridge] = true;
                int previous = bridgeOwner[bridge];
                if (previous >= 0 && !AssignBridge(previous, visited))
                    continue;
                bridgeOwner[bridge] = contactIndex;
                contactBridge[contactIndex] = bridge;
                return true;
            }
            return false;
        }

        for (int contact = 0; contact < pointContacts.Count; contact++)
            AssignBridge(contact, new bool[bridgeMarks.Count]);
        for (int bridge = 0; bridge < bridgeOwner.Length; bridge++)
            usedBridgeMarks[bridge] = bridgeOwner[bridge] >= 0;

        foreach (var contact in contacts.Where(contact => contact.Kind == SegmentIntersectionKind.CollinearOverlap))
        {
            issues.Add(
                new GraphGeometryIssue(GraphGeometryIssueKind.EdgeOverlap, contact.Primary.Id, contact.Secondary.Id, contact.At)
            );
        }
        // An unmarked crossing is a broken promise, so it can only be raised against a layout that
        // made one. A layout that classified its routes did: an accepted pair lies in a planar
        // embedding and must not cross, and a residual route's crossing is unavoidable and must
        // carry a jump. Hierarchical, Tree and a hand-built graph classify nothing and promise
        // nothing, so their crossings are ordinary drawing, not defects - a 241-object script is
        // not planar and reporting each of its crossings refused a drawing that was otherwise
        // clean. Marking them instead was measured and rejected: on a dense graph it manufactures
        // a jump per crossing and cost 3.5x the routing budget.
        bool claimsPlanarity =
            bridgeMarks.Count > 0
            || graph.Edges.Any(edge => (edge.IsPlanarAcceptedRoute || edge.IsResidualRoute) && graph.EdgeEndpointsVisible(edge));
        for (int contact = 0; claimsPlanarity && contact < pointContacts.Count; contact++)
        {
            if (contactBridge[contact] < 0)
            {
                unmarkedCrossings++;
                LogicalContact missing = pointContacts[contact];
                issues.Add(
                    new GraphGeometryIssue(
                        GraphGeometryIssueKind.UnmarkedCrossing,
                        missing.Primary.Id,
                        missing.Secondary.Id,
                        missing.At
                    )
                );
            }
        }

        for (int bridge = 0; bridge < bridgeMarks.Count; bridge++)
        {
            if (usedBridgeMarks[bridge])
                continue;
            unmarkedCrossings++;
            GraphBridge extra = bridgeMarks[bridge];
            issues.Add(
                new GraphGeometryIssue(GraphGeometryIssueKind.UnmarkedCrossing, extra.OverEdgeId, extra.UnderEdgeId, extra.At)
            );
        }

        int edgeOverlaps = contacts.Count(contact => contact.Kind == SegmentIntersectionKind.CollinearOverlap);
        int crossings = contacts.Count - edgeOverlaps;

        return new GraphGeometryMetrics(
            nodeOverlaps,
            footprintOverlaps,
            edgeNodeIntersections,
            edgeOverlaps,
            crossings,
            unmarkedCrossings,
            bridgeMarks.Count,
            bends,
            edgeLength,
            clock.ElapsedMilliseconds,
            issues
        );
    }

    /// <summary>
    /// Publishes jumps at the exact line tessellation used by painting, hit-testing, and
    /// validation. The unified router works on its pre-rounded control polyline; a SmoothStep
    /// corner can move a crossing, so bridge coordinates must be finalized after rendering.
    /// </summary>
    internal static IReadOnlyList<GraphBridge> BuildRenderedBridges(NodeGraph graph, float radius)
    {
        if (!graph.Edges.Any(edge => edge.IsResidualRoute && graph.EdgeEndpointsVisible(edge)))
            return [];
        var rendered = graph
            .Edges.Where(graph.EdgeEndpointsVisible)
            .Select(edge => new RenderedEdge(edge, graph.RenderedPathFor(edge)))
            .ToList();
        return FindContacts(rendered)
            .Where(contact =>
                contact.Kind != SegmentIntersectionKind.CollinearOverlap
                && (contact.Primary.IsResidualRoute || contact.Secondary.IsResidualRoute)
            )
            .Select(contact =>
            {
                GraphEdge over =
                    CompareBridgePriority(contact.Primary, contact.Secondary) <= 0 ? contact.Primary : contact.Secondary;
                GraphEdge under = ReferenceEquals(over, contact.Primary) ? contact.Secondary : contact.Primary;
                return new GraphBridge(over.Id, under.Id, contact.At, radius);
            })
            .OrderBy(bridge => bridge.OverEdgeId, StringComparer.Ordinal)
            .ThenBy(bridge => bridge.UnderEdgeId, StringComparer.Ordinal)
            .ThenBy(bridge => bridge.At.X)
            .ThenBy(bridge => bridge.At.Y)
            .ToList();
    }

    private static List<LogicalContact> FindContacts(IReadOnlyList<RenderedEdge> rendered)
    {
        var segmentIndex = new GraphSpatialIndex<RouteSegment>(IndexCellSize);
        var contacts = new List<LogicalContact>();
        foreach (RenderedEdge route in rendered)
        {
            foreach (var painted in route.Path.Segments)
            {
                var current = new RouteSegment(route.Edge, painted.Start, painted.End);
                foreach (RouteSegment previous in segmentIndex.QuerySparse(Bounds(current.A, current.B)))
                {
                    if (ReferenceEquals(previous.Edge, current.Edge))
                        continue;

                    RouteSegment primary =
                        StringComparer.Ordinal.Compare(previous.Edge.Id, current.Edge.Id) <= 0 ? previous : current;
                    RouteSegment secondary = ReferenceEquals(primary, previous) ? current : previous;
                    SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                        primary.A,
                        primary.B,
                        secondary.A,
                        secondary.B
                    );
                    if (kind is SegmentIntersectionKind.None or SegmentIntersectionKind.SharedEndpoint)
                        continue;
                    if (kind == SegmentIntersectionKind.CollinearOverlap)
                        AddOverlapContact(contacts, primary, secondary);
                    else
                        AddPointContact(
                            contacts,
                            primary,
                            secondary,
                            kind,
                            GraphGeometry.Contact(primary.A, primary.B, secondary.A, secondary.B, kind)
                        );
                }
                segmentIndex.Add(current, Bounds(current.A, current.B));
            }
        }
        return contacts;
    }

    private static int CompareBridgePriority(GraphEdge left, GraphEdge right)
    {
        int priority = right.SemanticRoutingPriority.CompareTo(left.SemanticRoutingPriority);
        return priority != 0 ? priority : StringComparer.Ordinal.Compare(left.Id, right.Id);
    }

    private static bool Matches(LogicalContact contact, GraphBridge bridge)
    {
        bool samePair =
            (
                string.Equals(contact.Primary.Id, bridge.OverEdgeId, StringComparison.Ordinal)
                && string.Equals(contact.Secondary.Id, bridge.UnderEdgeId, StringComparison.Ordinal)
            )
            || (
                string.Equals(contact.Primary.Id, bridge.UnderEdgeId, StringComparison.Ordinal)
                && string.Equals(contact.Secondary.Id, bridge.OverEdgeId, StringComparison.Ordinal)
            );
        return samePair
            && MathF.Abs(contact.At.X - bridge.At.X) <= BridgeTolerance
            && MathF.Abs(contact.At.Y - bridge.At.Y) <= BridgeTolerance;
    }

    private static float DistanceSquared(GraphPoint first, GraphPoint second)
    {
        float dx = first.X - second.X;
        float dy = first.Y - second.Y;
        return (dx * dx) + (dy * dy);
    }

    private static int ReportNodeOverlaps(
        IReadOnlyList<GraphNode> nodes,
        GraphSpatialIndex<int> index,
        Func<GraphNode, GraphRect> bounds,
        GraphGeometryIssueKind kind,
        List<GraphGeometryIssue> issues
    )
    {
        int count = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            GraphRect first = bounds(nodes[i]);
            foreach (int other in index.QuerySparse(first))
            {
                if (other <= i)
                    continue;

                count++;
                issues.Add(new GraphGeometryIssue(kind, nodes[i].Id, nodes[other].Id, OverlapPoint(first, bounds(nodes[other]))));
            }
        }

        return count;
    }

    private static int ReportEdgeNodeIntersections(
        GraphEdge edge,
        RenderedEdgePath path,
        IReadOnlyList<GraphNode> nodes,
        GraphSpatialIndex<int> obstacleIndex,
        List<GraphGeometryIssue> issues
    )
    {
        int count = 0;
        var reported = new HashSet<int>();
        foreach (var painted in path.Segments)
        {
            GraphPoint a = painted.Start;
            GraphPoint b = painted.End;
            foreach (int nodeIndex in obstacleIndex.QuerySparse(Bounds(a, b)))
            {
                GraphNode node = nodes[nodeIndex];
                if (reported.Contains(nodeIndex) || node.Id == edge.SourceId || node.Id == edge.TargetId)
                    continue;
                if (!GraphGeometry.SegmentIntersectsRect(a, b, node.ObstacleBounds))
                    continue;

                reported.Add(nodeIndex);
                count++;
                issues.Add(
                    new GraphGeometryIssue(
                        GraphGeometryIssueKind.EdgeNode,
                        edge.Id,
                        node.Id,
                        SegmentRectanglePoint(a, b, node.ObstacleBounds)
                    )
                );
            }
        }

        return count;
    }

    private static int CountBends(EdgePath? path)
    {
        if (path is null)
            return 0;

        int bends = 0;
        var current = default(GraphPoint);
        var direction = default(GraphPoint?);
        foreach (var segment in path.Segments)
        {
            if (segment.Kind == EdgeSegmentKind.MoveTo)
            {
                current = segment.To;
                direction = null;
                continue;
            }

            if (segment.Kind == EdgeSegmentKind.ArcTo)
            {
                bends++;
                direction = null;
                current = segment.To;
                continue;
            }

            if (segment.Kind == EdgeSegmentKind.CubicTo)
            {
                direction = null;
                current = segment.To;
                continue;
            }

            var next = new GraphPoint(segment.To.X - current.X, segment.To.Y - current.Y);
            if (direction is { } previous && MathF.Abs((previous.X * next.Y) - (previous.Y * next.X)) > GraphGeometry.Epsilon)
                bends++;
            direction = next;
            current = segment.To;
        }

        return bends;
    }

    private static float Length(RenderedEdgePath path)
    {
        float total = 0f;
        foreach (var segment in path.Segments)
        {
            float dx = segment.End.X - segment.Start.X;
            float dy = segment.End.Y - segment.Start.Y;
            total += MathF.Sqrt((dx * dx) + (dy * dy));
        }

        return total;
    }

    private static GraphRect ContentBounds(GraphNode node) => new(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);

    private static GraphRect Bounds(GraphPoint a, GraphPoint b) =>
        new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y));

    private static GraphPoint OverlapPoint(GraphRect a, GraphRect b) =>
        new(
            MathF.Max(MathF.Min(a.X, a.Right), MathF.Min(b.X, b.Right)),
            MathF.Max(MathF.Min(a.Y, a.Bottom), MathF.Min(b.Y, b.Bottom))
        );

    private static GraphPoint SegmentRectanglePoint(GraphPoint a, GraphPoint b, GraphRect rect)
    {
        if (Contains(rect, a))
            return a;
        foreach (var (start, end) in RectangleEdges(rect))
        {
            if (GraphGeometry.IntersectSegments(a, b, start, end) is not SegmentIntersectionKind.None)
                return IntersectionPoint(a, b, start, end);
        }

        return a;
    }

    private static IEnumerable<(GraphPoint Start, GraphPoint End)> RectangleEdges(GraphRect rect)
    {
        float left = MathF.Min(rect.X, rect.Right);
        float right = MathF.Max(rect.X, rect.Right);
        float top = MathF.Min(rect.Y, rect.Bottom);
        float bottom = MathF.Max(rect.Y, rect.Bottom);
        yield return (new GraphPoint(left, top), new GraphPoint(right, top));
        yield return (new GraphPoint(right, top), new GraphPoint(right, bottom));
        yield return (new GraphPoint(right, bottom), new GraphPoint(left, bottom));
        yield return (new GraphPoint(left, bottom), new GraphPoint(left, top));
    }

    private static bool Contains(GraphRect rect, GraphPoint point) =>
        point.X >= MathF.Min(rect.X, rect.Right) - GraphGeometry.Epsilon
        && point.X <= MathF.Max(rect.X, rect.Right) + GraphGeometry.Epsilon
        && point.Y >= MathF.Min(rect.Y, rect.Bottom) - GraphGeometry.Epsilon
        && point.Y <= MathF.Max(rect.Y, rect.Bottom) + GraphGeometry.Epsilon;

    private static GraphPoint IntersectionPoint(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(a, b, c, d);
        if (kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.EndpointOnInterior)
            return GraphGeometry.ContactPoint(a, b, c, d, kind);

        GraphPoint[] candidates = new[] { a, b, c, d }
            .Where(point => Contains(a, b, point) && Contains(c, d, point))
            .OrderBy(point => point.X)
            .ThenBy(point => point.Y)
            .ToArray();
        return candidates.Length > 0
            ? candidates[0]
            : new[] { a, b, c, d }.OrderBy(point => point.X).ThenBy(point => point.Y).First();
    }

    private static bool Contains(GraphPoint a, GraphPoint b, GraphPoint point) =>
        MathF.Abs(((b.X - a.X) * (point.Y - a.Y)) - ((b.Y - a.Y) * (point.X - a.X))) <= GraphGeometry.Epsilon
        && point.X >= MathF.Min(a.X, b.X) - GraphGeometry.Epsilon
        && point.X <= MathF.Max(a.X, b.X) + GraphGeometry.Epsilon
        && point.Y >= MathF.Min(a.Y, b.Y) - GraphGeometry.Epsilon
        && point.Y <= MathF.Max(a.Y, b.Y) + GraphGeometry.Epsilon;

    private static void AddPointContact(
        List<LogicalContact> contacts,
        RouteSegment primary,
        RouteSegment secondary,
        SegmentIntersectionKind kind,
        GraphContact point
    )
    {
        LogicalContact? duplicate = contacts.FirstOrDefault(contact =>
            ReferenceEquals(contact.Primary, primary.Edge)
            && ReferenceEquals(contact.Secondary, secondary.Edge)
            && contact.Identity == point.Identity
        );
        if (duplicate is not null)
        {
            if (kind > duplicate.Kind)
                duplicate.Kind = kind;
            return;
        }

        contacts.Add(new LogicalContact(primary.Edge, secondary.Edge, kind, point.At) { Identity = point.Identity });
    }

    private static void AddOverlapContact(List<LogicalContact> contacts, RouteSegment primary, RouteSegment secondary)
    {
        var span = OverlapSpan(primary.A, primary.B, secondary.A, secondary.B);
        foreach (var contact in contacts)
        {
            if (
                !ReferenceEquals(contact.Primary, primary.Edge)
                || !ReferenceEquals(contact.Secondary, secondary.Edge)
                || contact.Kind != SegmentIntersectionKind.CollinearOverlap
                || contact.Span is null
                || GraphGeometry.IntersectSegments(contact.Span.Start, contact.Span.End, span.Start, span.End)
                    == SegmentIntersectionKind.None
            )
                continue;

            contact.Span = UnionSpan(contact.Span, span);
            contact.At = contact.Span.Start;
            return;
        }

        contacts.Add(
            new LogicalContact(primary.Edge, secondary.Edge, SegmentIntersectionKind.CollinearOverlap, span.Start) { Span = span }
        );
    }

    private static ContactSpan OverlapSpan(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        bool useX = MathF.Abs(b.X - a.X) >= MathF.Abs(b.Y - a.Y);
        float a0 = useX ? a.X : a.Y;
        float a1 = useX ? b.X : b.Y;
        float c0 = useX ? c.X : c.Y;
        float c1 = useX ? d.X : d.Y;
        float low = MathF.Max(MathF.Min(a0, a1), MathF.Min(c0, c1));
        float high = MathF.Min(MathF.Max(a0, a1), MathF.Max(c0, c1));
        return new ContactSpan(PointAt(a, b, useX, low), PointAt(a, b, useX, high));
    }

    private static ContactSpan UnionSpan(ContactSpan first, ContactSpan second)
    {
        bool useX = MathF.Abs(first.End.X - first.Start.X) >= MathF.Abs(first.End.Y - first.Start.Y);
        var points = new[] { first.Start, first.End, second.Start, second.End };
        return new ContactSpan(
            points.OrderBy(point => useX ? point.X : point.Y).First(),
            points.OrderByDescending(point => useX ? point.X : point.Y).First()
        );
    }

    private static GraphPoint PointAt(GraphPoint a, GraphPoint b, bool useX, float value)
    {
        float delta = useX ? b.X - a.X : b.Y - a.Y;
        if (MathF.Abs(delta) <= GraphGeometry.Epsilon)
            return a;
        float t = (value - (useX ? a.X : a.Y)) / delta;
        return new GraphPoint(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
    }

    private sealed record RenderedEdge(GraphEdge Edge, RenderedEdgePath Path);

    private sealed record RouteSegment(GraphEdge Edge, GraphPoint A, GraphPoint B);

    private sealed class LogicalContact(GraphEdge primary, GraphEdge secondary, SegmentIntersectionKind kind, GraphPoint at)
    {
        public GraphEdge Primary { get; } = primary;
        public GraphEdge Secondary { get; } = secondary;
        public SegmentIntersectionKind Kind { get; set; } = kind;
        public GraphPoint At { get; set; } = at;
        public ExactContactIdentity? Identity { get; init; }
        public ContactSpan? Span { get; set; }
    }

    private sealed record ContactSpan(GraphPoint Start, GraphPoint End);
}

namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Exact, deterministic validation over the paths currently rendered by a <see cref="NodeGraph"/>.</summary>
internal static class GraphGeometryValidator
{
    private const float IndexCellSize = 128f;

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
        int footprintOverlaps = ReportNodeOverlaps(nodes, obstacleIndex, node => node.ObstacleBounds, GraphGeometryIssueKind.FootprintFootprint, issues);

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

        var segmentIndex = new GraphSpatialIndex<RouteSegment>(IndexCellSize);
        int edgeOverlaps = 0;
        int crossings = 0;
        int unmarkedCrossings = 0;
        foreach (var route in rendered)
        {
            for (int segment = 1; segment < route.Path.Count; segment++)
            {
                var current = new RouteSegment(route.Edge, route.Path[segment - 1], route.Path[segment]);
                foreach (var previous in segmentIndex.Query(Bounds(current.A, current.B)))
                {
                    if (ReferenceEquals(previous.Edge, current.Edge))
                        continue;

                    SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(previous.A, previous.B, current.A, current.B);
                    if (kind is SegmentIntersectionKind.None or SegmentIntersectionKind.SharedEndpoint)
                        continue;

                    var at = IntersectionPoint(previous.A, previous.B, current.A, current.B);
                    if (kind == SegmentIntersectionKind.CollinearOverlap)
                    {
                        edgeOverlaps++;
                        issues.Add(new GraphGeometryIssue(GraphGeometryIssueKind.EdgeOverlap, previous.Edge.Id, current.Edge.Id, at));
                        continue;
                    }

                    crossings++;
                    unmarkedCrossings++;
                    issues.Add(new GraphGeometryIssue(GraphGeometryIssueKind.UnmarkedCrossing, previous.Edge.Id, current.Edge.Id, at));
                }

                segmentIndex.Add(current, Bounds(current.A, current.B));
            }
        }

        return new GraphGeometryMetrics(
            nodeOverlaps,
            footprintOverlaps,
            edgeNodeIntersections,
            edgeOverlaps,
            crossings,
            unmarkedCrossings,
            Bridges: 0,
            bends,
            edgeLength,
            clock.ElapsedMilliseconds,
            issues);
    }

    private static int ReportNodeOverlaps(
        IReadOnlyList<GraphNode> nodes,
        GraphSpatialIndex<int> index,
        Func<GraphNode, GraphRect> bounds,
        GraphGeometryIssueKind kind,
        List<GraphGeometryIssue> issues)
    {
        int count = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            GraphRect first = bounds(nodes[i]);
            foreach (int other in index.Query(first))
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
        IReadOnlyList<GraphPoint> path,
        IReadOnlyList<GraphNode> nodes,
        GraphSpatialIndex<int> obstacleIndex,
        List<GraphGeometryIssue> issues)
    {
        int count = 0;
        var reported = new HashSet<int>();
        for (int segment = 1; segment < path.Count; segment++)
        {
            GraphPoint a = path[segment - 1];
            GraphPoint b = path[segment];
            foreach (int nodeIndex in obstacleIndex.Query(Bounds(a, b)))
            {
                GraphNode node = nodes[nodeIndex];
                if (reported.Contains(nodeIndex) || node.Id == edge.SourceId || node.Id == edge.TargetId)
                    continue;
                if (!GraphGeometry.SegmentIntersectsRect(a, b, node.ObstacleBounds))
                    continue;

                reported.Add(nodeIndex);
                count++;
                issues.Add(new GraphGeometryIssue(GraphGeometryIssueKind.EdgeNode, edge.Id, node.Id, SegmentRectanglePoint(a, b, node.ObstacleBounds)));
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

    private static float Length(IReadOnlyList<GraphPoint> path)
    {
        float total = 0f;
        for (int i = 1; i < path.Count; i++)
        {
            float dx = path[i].X - path[i - 1].X;
            float dy = path[i].Y - path[i - 1].Y;
            total += MathF.Sqrt((dx * dx) + (dy * dy));
        }

        return total;
    }

    private static GraphRect ContentBounds(GraphNode node) => new(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);

    private static GraphRect Bounds(GraphPoint a, GraphPoint b) => new(
        MathF.Min(a.X, b.X),
        MathF.Min(a.Y, b.Y),
        MathF.Abs(b.X - a.X),
        MathF.Abs(b.Y - a.Y));

    private static GraphPoint OverlapPoint(GraphRect a, GraphRect b) => new(
        MathF.Max(MathF.Min(a.X, a.Right), MathF.Min(b.X, b.Right)),
        MathF.Max(MathF.Min(a.Y, a.Bottom), MathF.Min(b.Y, b.Bottom)));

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
        float abX = b.X - a.X;
        float abY = b.Y - a.Y;
        float cdX = d.X - c.X;
        float cdY = d.Y - c.Y;
        float denominator = (abX * cdY) - (abY * cdX);
        if (MathF.Abs(denominator) > GraphGeometry.Epsilon)
        {
            float t = (((c.X - a.X) * cdY) - ((c.Y - a.Y) * cdX)) / denominator;
            return new GraphPoint(a.X + (t * abX), a.Y + (t * abY));
        }

        if (Contains(a, b, c))
            return c;
        if (Contains(a, b, d))
            return d;
        if (Contains(c, d, a))
            return a;
        return b;
    }

    private static bool Contains(GraphPoint a, GraphPoint b, GraphPoint point) =>
        MathF.Abs(((b.X - a.X) * (point.Y - a.Y)) - ((b.Y - a.Y) * (point.X - a.X))) <= GraphGeometry.Epsilon
        && point.X >= MathF.Min(a.X, b.X) - GraphGeometry.Epsilon
        && point.X <= MathF.Max(a.X, b.X) + GraphGeometry.Epsilon
        && point.Y >= MathF.Min(a.Y, b.Y) - GraphGeometry.Epsilon
        && point.Y <= MathF.Max(a.Y, b.Y) + GraphGeometry.Epsilon;

    private sealed record RenderedEdge(GraphEdge Edge, IReadOnlyList<GraphPoint> Path);

    private sealed record RouteSegment(GraphEdge Edge, GraphPoint A, GraphPoint B);
}

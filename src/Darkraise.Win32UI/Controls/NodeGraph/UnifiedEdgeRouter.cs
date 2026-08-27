namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;

internal readonly record struct EdgePortCandidate(
    HandleSide Source,
    HandleSide Target,
    int Preference);

internal sealed record EdgeRouteRequest(
    string EdgeId,
    string SourceNodeId,
    string TargetNodeId,
    GraphRect SourceObstacle,
    GraphRect TargetObstacle,
    GraphEdgeRouting RequestedRouting,
    IReadOnlyList<EdgePortCandidate> Ports,
    bool IsResidual,
    int SemanticPriority)
{
    internal GraphPoint? SourcePort { get; init; }

    internal GraphPoint? TargetPort { get; init; }
}

internal sealed record EdgeRoute(
    string EdgeId,
    IReadOnlyList<GraphPoint> Points,
    HandleSide SourceSide,
    HandleSide TargetSide,
    GraphEdgeRouting Routing,
    int Crossings,
    int Bends,
    float Length)
{
    internal bool Searched { get; init; }
}

internal sealed record UnifiedRouteDiagnostics(
    int SpatialCandidates,
    int Expansions,
    int RipUps,
    long ElapsedMs);

internal sealed record UnifiedRouteResult(
    IReadOnlyList<EdgeRoute> Routes,
    string? Failure,
    UnifiedRouteDiagnostics Diagnostics);

/// <summary>
/// Chooses endpoint sides and path shape together. Broad-phase rectangle queries are followed by
/// the framework's exact predicates; neither visibility nor the chosen candidate depends on a
/// viewport, sampling interval, collection hash order, or elapsed time.
/// </summary>
internal static class UnifiedEdgeRouter
{
    private const float IndexCellSize = 128f;

    public static UnifiedRouteResult Compute(
        IReadOnlyList<EdgeRouteRequest> requests,
        IReadOnlyList<GraphRect> obstacles,
        float clearance) => Compute(requests, obstacles, clearance, bundleFanIn: false);

    internal static UnifiedRouteResult Compute(
        IReadOnlyList<EdgeRouteRequest> requests,
        IReadOnlyList<GraphRect> obstacles,
        float clearance,
        bool bundleFanIn)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(obstacles);
        if (!float.IsFinite(clearance) || clearance < 0f)
            throw new ArgumentOutOfRangeException(nameof(clearance));

        var clock = Stopwatch.StartNew();
        var orderedObstacles = obstacles
            .Concat(requests.SelectMany(request => new[] { request.SourceObstacle, request.TargetObstacle }))
            .Distinct()
            .OrderBy(rect => rect.X)
            .ThenBy(rect => rect.Y)
            .ThenBy(rect => rect.Width)
            .ThenBy(rect => rect.Height)
            .ToList();
        var grown = orderedObstacles.Select(rect => Grow(rect, clearance)).ToList();
        var obstacleIndex = new GraphSpatialIndex<int>(IndexCellSize);
        for (int i = 0; i < grown.Count; i++)
            obstacleIndex.Add(i, grown[i]);

        CorridorMap? corridorMap = orderedObstacles.Count == 0
            ? null
            : CorridorMap.Build(orderedObstacles, clearance);
        int spatialCandidates = 0;
        int expansions = 0;
        var chosen = new List<(EdgeRouteRequest Request, EdgeRoute Route)>();
        var failures = new List<string>();

        foreach (var request in requests
            .OrderBy(request => request.IsResidual)
            .ThenByDescending(request => request.SemanticPriority)
            .ThenBy(request => request.EdgeId, StringComparer.Ordinal))
        {
            if (request.Ports.Count == 1
                && request.RequestedRouting is GraphEdgeRouting.Step or GraphEdgeRouting.SmoothStep)
            {
                EdgePortCandidate port = request.Ports[0];
                GraphPoint source = request.SourcePort ?? Port(request.SourceObstacle, port.Source);
                GraphPoint target = request.TargetPort ?? Port(request.TargetObstacle, port.Target);
                var points = SmoothStepEdgeRouter.Polyline(
                    new EdgeRouteContext(source, port.Source, target, port.Target));
                chosen.Add((
                    request,
                    new EdgeRoute(
                        request.EdgeId,
                        points,
                        port.Source,
                        port.Target,
                        PolylineRouting(request.RequestedRouting),
                        0,
                        CountBends(points),
                        Length(points))));
                continue;
            }

            Candidate? best = null;
            foreach (var port in OrderedPorts(request))
            {
                GraphPoint source = request.SourcePort ?? Port(request.SourceObstacle, port.Source);
                GraphPoint target = request.TargetPort ?? Port(request.TargetObstacle, port.Target);

                if (request.RequestedRouting is GraphEdgeRouting.Auto or GraphEdgeRouting.Straight)
                {
                    expansions++;
                    if (FacesOutward(source, port.Source, target, port.Target)
                        && IsVisible([source, target], request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates))
                    {
                        Consider(
                            new Candidate([source, target], port, GraphEdgeRouting.Straight, Searched: false),
                            request,
                            chosen,
                            ref best);
                    }
                }

                if (request.RequestedRouting == GraphEdgeRouting.Straight)
                    continue;

                expansions++;
                var plain = SmoothStepEdgeRouter.Polyline(
                    new EdgeRouteContext(source, port.Source, target, port.Target));
                if (IsVisible(plain, request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates))
                {
                    Consider(
                        new Candidate(plain, port, PolylineRouting(request.RequestedRouting), Searched: false),
                        request,
                        chosen,
                        ref best);
                }

                if (corridorMap is null)
                    continue;

                int sourceObstacle = orderedObstacles.IndexOf(request.SourceObstacle);
                int targetObstacle = orderedObstacles.IndexOf(request.TargetObstacle);
                if (sourceObstacle < 0 || targetObstacle < 0)
                    continue;

                expansions++;
                var corridor = CorridorRouter.Compute(
                    corridorMap,
                    [new CorridorRouter.Request(
                        request.EdgeId,
                        source,
                        port.Source,
                        sourceObstacle,
                        target,
                        port.Target,
                        targetObstacle)],
                    bundleFanIn: false).Routes.Single();
                if (!corridor.Occluded
                    && IsVisible(corridor.Points, request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates))
                {
                    Consider(
                        new Candidate(corridor.Points, port, PolylineRouting(request.RequestedRouting), corridor.Searched),
                        request,
                        chosen,
                        ref best);
                }
            }

            if (best is null)
            {
                failures.Add(request.EdgeId);
                continue;
            }

            var winner = best.Value;
            chosen.Add((
                request,
                new EdgeRoute(
                    request.EdgeId,
                    winner.Points,
                    winner.Port.Source,
                    winner.Port.Target,
                    winner.Routing,
                    winner.Crossings,
                    winner.Bends,
                    winner.Length)
                {
                    Searched = winner.Searched,
                }));
        }

        if (corridorMap is not null)
            failures.AddRange(PackPolylineRoutes(
                chosen,
                corridorMap,
                orderedObstacles,
                grown,
                obstacleIndex,
                bundleFanIn,
                ref spatialCandidates));
        if (!bundleFanIn)
            RemoveSharedInteriorRoutes(chosen, failures);
        UpdateCrossings(chosen);

        clock.Stop();
        return new UnifiedRouteResult(
            chosen.Select(item => item.Route).ToList(),
            failures.Count == 0
                ? null
                : $"No valid route for: {string.Join(", ", failures.Distinct().Order(StringComparer.Ordinal))}",
            new UnifiedRouteDiagnostics(spatialCandidates, expansions, 0, clock.ElapsedMilliseconds));
    }

    private static IEnumerable<EdgePortCandidate> OrderedPorts(EdgeRouteRequest request)
    {
        GraphPoint source = Centre(request.SourceObstacle);
        GraphPoint target = Centre(request.TargetObstacle);
        HandleSide geometricSource = DominantSide(target.X - source.X, target.Y - source.Y);
        HandleSide geometricTarget = Opposite(geometricSource);
        return request.Ports
            .OrderBy(port => port.Preference)
            .ThenBy(port => (port.Source == geometricSource ? 0 : 1) + (port.Target == geometricTarget ? 0 : 1))
            .ThenBy(port => port.Source)
            .ThenBy(port => port.Target);
    }

    private static void Consider(
        Candidate candidate,
        EdgeRouteRequest request,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        ref Candidate? best)
    {
        int disallowedCrossings = 0;
        int crossings = 0;
        int overlaps = 0;
        foreach (var previous in chosen)
        {
            foreach (var (_, _, kind) in GraphGeometry.PolylineIntersections(candidate.Points, previous.Route.Points))
            {
                switch (kind)
                {
                    case SegmentIntersectionKind.SharedEndpoint:
                        break;
                    case SegmentIntersectionKind.Proper:
                        crossings++;
                        if (!request.IsResidual && !previous.Request.IsResidual)
                            disallowedCrossings++;
                        break;
                    default:
                        overlaps++;
                        break;
                }
            }
        }

        if (overlaps > 0 && candidate.Routing == GraphEdgeRouting.Straight)
            return;

        candidate = candidate with
        {
            DisallowedCrossings = disallowedCrossings,
            Overlaps = overlaps,
            Crossings = crossings,
            Bends = CountBends(candidate.Points),
            Length = Length(candidate.Points),
        };
        if (best is null || Compare(candidate, best.Value, request.EdgeId) < 0)
            best = candidate;
    }

    private static int Compare(Candidate left, Candidate right, string routeId)
    {
        int comparison = left.DisallowedCrossings.CompareTo(right.DisallowedCrossings);
        if (comparison != 0)
            return comparison;
        comparison = left.Overlaps.CompareTo(right.Overlaps);
        if (comparison != 0)
            return comparison;
        comparison = left.Crossings.CompareTo(right.Crossings);
        if (comparison != 0)
            return comparison;
        comparison = left.Bends.CompareTo(right.Bends);
        if (comparison != 0)
            return comparison;
        comparison = left.Length.CompareTo(right.Length);
        if (comparison != 0)
            return comparison;
        comparison = left.Port.Preference.CompareTo(right.Port.Preference);
        if (comparison != 0)
            return comparison;
        _ = routeId; // Request iteration is already stable by ordinal route id.
        comparison = left.Port.Source.CompareTo(right.Port.Source);
        return comparison != 0 ? comparison : left.Port.Target.CompareTo(right.Port.Target);
    }

    private static IReadOnlyList<string> PackPolylineRoutes(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        CorridorMap map,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        bool bundleFanIn,
        ref int spatialCandidates)
    {
        var requests = new List<CorridorRouter.Request>();
        var requestedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in chosen)
        {
            if (item.Route.Routing == GraphEdgeRouting.Straight)
                continue;

            int sourceObstacle = IndexOf(obstacles, item.Request.SourceObstacle);
            int targetObstacle = IndexOf(obstacles, item.Request.TargetObstacle);
            if (sourceObstacle < 0 || targetObstacle < 0)
                continue;
            requestedIds.Add(item.Request.EdgeId);
            requests.Add(new CorridorRouter.Request(
                item.Request.EdgeId,
                item.Request.SourcePort ?? Port(item.Request.SourceObstacle, item.Route.SourceSide),
                item.Route.SourceSide,
                sourceObstacle,
                item.Request.TargetPort ?? Port(item.Request.TargetObstacle, item.Route.TargetSide),
                item.Route.TargetSide,
                targetObstacle));
        }

        if (requests.Count == 0)
            return [];

        var packed = CorridorRouter.Compute(map, requests, bundleFanIn).Routes
            .Where(route => !route.Occluded)
            .ToDictionary(route => route.EdgeId, StringComparer.Ordinal);
        var failures = new List<string>();
        for (int i = chosen.Count - 1; i >= 0; i--)
        {
            var item = chosen[i];
            if (!requestedIds.Contains(item.Request.EdgeId))
                continue;
            if (!packed.TryGetValue(item.Request.EdgeId, out var route))
            {
                failures.Add(item.Request.EdgeId);
                chosen.RemoveAt(i);
                continue;
            }
            if (!IsVisible(route.Points, item.Request, obstacles, grown, obstacleIndex, ref spatialCandidates))
            {
                failures.Add(item.Request.EdgeId);
                chosen.RemoveAt(i);
                continue;
            }
            chosen[i] = (item.Request, item.Route with
            {
                Points = route.Points,
                Bends = CountBends(route.Points),
                Length = Length(route.Points),
                Searched = route.Searched,
            });
        }

        return failures;
    }

    private static void RemoveSharedInteriorRoutes(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        List<string> failures)
    {
        for (int candidate = 1; candidate < chosen.Count;)
        {
            if (HasFixedPort(chosen[candidate].Request))
            {
                candidate++;
                continue;
            }

            bool sharesInterior = false;
            for (int accepted = 0; accepted < candidate && !sharesInterior; accepted++)
            {
                // A fixed authored handle cannot be moved to another port without changing public
                // source semantics. Keep that legacy path (and explicit fan-in) authoritative;
                // unified perimeter candidates are free to reject a shared interior run.
                if (HasFixedPort(chosen[accepted].Request))
                    continue;
                sharesInterior = GraphGeometry
                    .PolylineIntersections(chosen[accepted].Route.Points, chosen[candidate].Route.Points)
                    .Any(intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap);
            }

            if (!sharesInterior)
            {
                candidate++;
                continue;
            }

            failures.Add(chosen[candidate].Request.EdgeId);
            chosen.RemoveAt(candidate);
        }
    }

    private static bool HasFixedPort(EdgeRouteRequest request) =>
        request.SourcePort is not null || request.TargetPort is not null;

    private static void UpdateCrossings(List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen)
    {
        var crossings = new int[chosen.Count];
        var index = new GraphSpatialIndex<IndexedSegment>(IndexCellSize);
        for (int i = 0; i < chosen.Count; i++)
        {
            var points = chosen[i].Route.Points;
            for (int segment = 1; segment < points.Count; segment++)
            {
                GraphPoint a = points[segment - 1];
                GraphPoint b = points[segment];
                var bounds = SegmentBounds(a, b);
                foreach (var previous in index.Query(bounds))
                {
                    if (previous.Route == i
                        || GraphGeometry.IntersectSegments(previous.A, previous.B, a, b) != SegmentIntersectionKind.Proper)
                        continue;
                    crossings[i]++;
                    crossings[previous.Route]++;
                }
                index.Add(new IndexedSegment(i, a, b), bounds);
            }
        }

        for (int i = 0; i < chosen.Count; i++)
            chosen[i] = (chosen[i].Request, chosen[i].Route with { Crossings = crossings[i] });
    }

    private static GraphRect SegmentBounds(GraphPoint a, GraphPoint b) => new(
        MathF.Min(a.X, b.X),
        MathF.Min(a.Y, b.Y),
        MathF.Abs(b.X - a.X),
        MathF.Abs(b.Y - a.Y));

    private static bool IsVisible(
        IReadOnlyList<GraphPoint> points,
        EdgeRouteRequest request,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        ref int spatialCandidates)
    {
        for (int i = 1; i < points.Count; i++)
        {
            GraphPoint a = points[i - 1];
            GraphPoint b = points[i];
            var bounds = new GraphRect(
                MathF.Min(a.X, b.X),
                MathF.Min(a.Y, b.Y),
                MathF.Abs(b.X - a.X),
                MathF.Abs(b.Y - a.Y));
            var candidates = obstacleIndex.Query(bounds);
            spatialCandidates += candidates.Count;
            foreach (int candidate in candidates)
            {
                if (obstacles[candidate] == request.SourceObstacle || obstacles[candidate] == request.TargetObstacle)
                    continue;
                if (GraphGeometry.SegmentIntersectsRect(a, b, grown[candidate]))
                    return false;
            }
        }

        return true;
    }

    private static bool FacesOutward(GraphPoint source, HandleSide sourceSide, GraphPoint target, HandleSide targetSide)
    {
        float dx = target.X - source.X;
        float dy = target.Y - source.Y;
        var sourceNormal = Normal(sourceSide);
        var targetNormal = Normal(targetSide);
        return (dx * sourceNormal.X) + (dy * sourceNormal.Y) >= -GraphGeometry.Epsilon
            && (dx * targetNormal.X) + (dy * targetNormal.Y) <= GraphGeometry.Epsilon;
    }

    private static GraphEdgeRouting PolylineRouting(GraphEdgeRouting requested) =>
        requested == GraphEdgeRouting.Step ? GraphEdgeRouting.Step : GraphEdgeRouting.SmoothStep;

    private static GraphPoint Port(GraphRect rect, HandleSide side) => side switch
    {
        HandleSide.Left => new GraphPoint(rect.X, rect.Y + (rect.Height / 2f)),
        HandleSide.Right => new GraphPoint(rect.Right, rect.Y + (rect.Height / 2f)),
        HandleSide.Top => new GraphPoint(rect.X + (rect.Width / 2f), rect.Y),
        _ => new GraphPoint(rect.X + (rect.Width / 2f), rect.Bottom),
    };

    private static GraphPoint Centre(GraphRect rect) =>
        new(rect.X + (rect.Width / 2f), rect.Y + (rect.Height / 2f));

    private static GraphPoint Normal(HandleSide side) => side switch
    {
        HandleSide.Left => new GraphPoint(-1f, 0f),
        HandleSide.Right => new GraphPoint(1f, 0f),
        HandleSide.Top => new GraphPoint(0f, -1f),
        _ => new GraphPoint(0f, 1f),
    };

    private static HandleSide DominantSide(float dx, float dy) =>
        MathF.Abs(dx) >= MathF.Abs(dy)
            ? (dx >= 0f ? HandleSide.Right : HandleSide.Left)
            : (dy >= 0f ? HandleSide.Bottom : HandleSide.Top);

    private static HandleSide Opposite(HandleSide side) => side switch
    {
        HandleSide.Left => HandleSide.Right,
        HandleSide.Right => HandleSide.Left,
        HandleSide.Top => HandleSide.Bottom,
        _ => HandleSide.Top,
    };

    private static int CountBends(IReadOnlyList<GraphPoint> points)
    {
        int bends = 0;
        for (int i = 2; i < points.Count; i++)
        {
            float ax = points[i - 1].X - points[i - 2].X;
            float ay = points[i - 1].Y - points[i - 2].Y;
            float bx = points[i].X - points[i - 1].X;
            float by = points[i].Y - points[i - 1].Y;
            if (MathF.Abs((ax * by) - (ay * bx)) > GraphGeometry.Epsilon)
                bends++;
        }

        return bends;
    }

    private static float Length(IReadOnlyList<GraphPoint> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float dx = points[i].X - points[i - 1].X;
            float dy = points[i].Y - points[i - 1].Y;
            length += MathF.Sqrt((dx * dx) + (dy * dy));
        }

        return length;
    }

    private static GraphRect Grow(GraphRect rect, float by) =>
        new(rect.X - by, rect.Y - by, rect.Width + (2f * by), rect.Height + (2f * by));

    private static int IndexOf(IReadOnlyList<GraphRect> rectangles, GraphRect value)
    {
        for (int i = 0; i < rectangles.Count; i++)
            if (rectangles[i] == value)
                return i;
        return -1;
    }

    private readonly record struct Candidate(
        IReadOnlyList<GraphPoint> Points,
        EdgePortCandidate Port,
        GraphEdgeRouting Routing,
        bool Searched,
        int DisallowedCrossings = 0,
        int Overlaps = 0,
        int Crossings = 0,
        int Bends = 0,
        float Length = 0f);

    private readonly record struct IndexedSegment(int Route, GraphPoint A, GraphPoint B);
}

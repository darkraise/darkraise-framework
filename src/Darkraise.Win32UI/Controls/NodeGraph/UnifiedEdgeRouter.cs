namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;

internal readonly record struct EdgePortCandidate(HandleSide Source, HandleSide Target, int Preference);

internal sealed record EdgeRouteRequest(
    string EdgeId,
    string SourceNodeId,
    string TargetNodeId,
    GraphRect SourceObstacle,
    GraphRect TargetObstacle,
    GraphEdgeRouting RequestedRouting,
    IReadOnlyList<EdgePortCandidate> Ports,
    bool IsResidual,
    int SemanticPriority
)
{
    internal GraphPoint? SourcePort { get; init; }

    internal GraphPoint? TargetPort { get; init; }

    internal bool SourcePortIsCyclic { get; init; }

    internal bool TargetPortIsCyclic { get; init; }

    internal IReadOnlyDictionary<HandleSide, GraphPoint>? SourcePorts { get; init; }

    internal IReadOnlyDictionary<HandleSide, GraphPoint>? TargetPorts { get; init; }

    internal IReadOnlyList<string> ParallelEdgeIds { get; init; } = [];

    internal bool IsSelfLoop { get; init; }

    internal bool IsPlanarAccepted { get; init; }

    internal int SourceRotationIndex { get; init; } = -1;

    internal int SourceRotationCount { get; init; }

    internal int TargetRotationIndex { get; init; } = -1;

    internal int TargetRotationCount { get; init; }
}

internal sealed record EdgeRoute(
    string EdgeId,
    IReadOnlyList<GraphPoint> Points,
    HandleSide SourceSide,
    HandleSide TargetSide,
    GraphEdgeRouting Routing,
    int Crossings,
    int Bends,
    float Length
)
{
    internal bool Searched { get; init; }
}

internal sealed record UnifiedRouteDiagnostics(int SpatialCandidates, int Expansions, int RipUps, long ElapsedMs)
{
    internal int ComponentExpansionRetries { get; init; }

    internal int ConflictCandidates { get; init; }

    internal int BridgeCandidates { get; init; }
}

internal sealed record UnifiedRouteFailure(string EdgeId, string Reason, int LocalRound, bool ExpansionRetried);

internal sealed record UnifiedRouteResult(IReadOnlyList<EdgeRoute> Routes, string? Failure, UnifiedRouteDiagnostics Diagnostics)
{
    internal IReadOnlyList<string> WalledIn { get; init; } = [];

    internal IReadOnlyList<GraphBridge> Bridges { get; init; } = [];

    internal IReadOnlyList<UnifiedRouteFailure> FailureDetails { get; init; } = [];
}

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
        float clearance
    ) => Compute(requests, obstacles, clearance, bundleFanIn: false);

    internal static UnifiedRouteResult Compute(
        IReadOnlyList<EdgeRouteRequest> requests,
        IReadOnlyList<GraphRect> obstacles,
        float clearance,
        bool bundleFanIn
    )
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

        CorridorMap? corridorMap = orderedObstacles.Count == 0 ? null : CorridorMap.Build(orderedObstacles, clearance);
        int spatialCandidates = 0;
        int expansions = 0;
        var chosen = new List<(EdgeRouteRequest Request, EdgeRoute Route)>();

        // Selection-phase mirror of chosen's segments. Only the main loop below feeds and reads
        // it: the bundling, lane and conflict passes that follow rewrite chosen and are not
        // reflected here.
        var chosenSegments = new RouteSegmentIndex(IndexCellSize);
        var obstacleOrdinal = new Dictionary<GraphRect, int>(orderedObstacles.Count);
        for (int i = 0; i < orderedObstacles.Count; i++)
            obstacleOrdinal.TryAdd(orderedObstacles[i], i);
        var failures = new List<string>();
        var directFailures = new List<UnifiedRouteFailure>();
        var deferredSelfLoops = new List<EdgeRouteRequest>();
        var orderedRequests = requests
            .OrderBy(request => request.IsResidual)
            .ThenByDescending(request => request.SemanticPriority)
            .ThenBy(request => request.EdgeId, StringComparer.Ordinal)
            .ToList();
        var selfLoopSlots = requests
            .Where(request => request.IsSelfLoop)
            .GroupBy(request => request.SourceNodeId, StringComparer.Ordinal)
            .SelectMany(group =>
                group
                    .OrderBy(request => request.EdgeId, StringComparer.Ordinal)
                    .Select((request, slot) => (request.EdgeId, Slot: slot))
            )
            .ToDictionary(item => item.EdgeId, item => item.Slot, StringComparer.Ordinal);

        foreach (var request in orderedRequests)
        {
            if (request.IsSelfLoop)
            {
                deferredSelfLoops.Add(request);
                continue;
            }

            if (request.Ports.Count == 1 && request.RequestedRouting is GraphEdgeRouting.Step or GraphEdgeRouting.SmoothStep)
            {
                EdgePortCandidate port = request.Ports[0];
                GraphPoint source = SourcePoint(request, port.Source);
                GraphPoint target = TargetPoint(request, port.Target);
                var points = SmoothStepEdgeRouter.Polyline(new EdgeRouteContext(source, port.Source, target, port.Target));
                chosen.Add(
                    (
                        request,
                        new EdgeRoute(
                            request.EdgeId,
                            points,
                            port.Source,
                            port.Target,
                            PolylineRouting(request.RequestedRouting),
                            0,
                            CountBends(points),
                            Length(points)
                        )
                    )
                );
                chosenSegments.Add(points, request.IsResidual);
                continue;
            }

            Candidate? best = null;
            bool first = true;
            foreach (var port in OrderedPorts(request))
            {
                bool authored = first;
                first = false;
                GraphPoint source = SourcePoint(request, port.Source);
                GraphPoint target = TargetPoint(request, port.Target);

                if (request.RequestedRouting is GraphEdgeRouting.Auto or GraphEdgeRouting.Straight)
                {
                    expansions++;
                    if (
                        FacesOutward(source, port.Source, target, port.Target)
                        && IsVisible([source, target], request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates)
                    )
                    {
                        Consider(
                            new Candidate([source, target], port, GraphEdgeRouting.Straight, Searched: false),
                            request,
                            chosenSegments,
                            ref best
                        );
                    }
                }

                if (request.RequestedRouting == GraphEdgeRouting.Straight)
                    continue;

                expansions++;
                var plain = SmoothStepEdgeRouter.Polyline(new EdgeRouteContext(source, port.Source, target, port.Target));
                if (IsVisible(plain, request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates))
                {
                    Consider(
                        new Candidate(plain, port, PolylineRouting(request.RequestedRouting), Searched: false),
                        request,
                        chosenSegments,
                        ref best
                    );
                    // The pair the consumer named draws a plain step clear of every card and of
                    // every route so far: take it. Every other side pair would cost a corridor
                    // search, and on a script-sized graph most links are such clean ones; the
                    // search is for the link a card blocks or another route crosses.
                    if (authored && port.Preference == 0 && best is { Crossings: 0, Overlaps: 0 } clean && clean.Port == port)
                        break;
                }

                if (corridorMap is null)
                    continue;

                if (
                    !obstacleOrdinal.TryGetValue(request.SourceObstacle, out int sourceObstacle)
                    || !obstacleOrdinal.TryGetValue(request.TargetObstacle, out int targetObstacle)
                )
                    continue;

                expansions++;
                var corridor = CorridorRouter
                    .Compute(
                        corridorMap,
                        [
                            new CorridorRouter.Request(
                                request.EdgeId,
                                source,
                                port.Source,
                                sourceObstacle,
                                target,
                                port.Target,
                                targetObstacle
                            ),
                        ],
                        bundleFanIn: false
                    )
                    .Routes.Single();
                if (
                    !corridor.Occluded
                    && IsVisible(corridor.Points, request, orderedObstacles, grown, obstacleIndex, ref spatialCandidates)
                )
                {
                    Consider(
                        new Candidate(corridor.Points, port, PolylineRouting(request.RequestedRouting), corridor.Searched),
                        request,
                        chosenSegments,
                        ref best
                    );
                }
            }

            if (best is null)
            {
                failures.Add(request.EdgeId);
                continue;
            }

            var winner = best.Value;
            chosen.Add(
                (
                    request,
                    new EdgeRoute(
                        request.EdgeId,
                        winner.Points,
                        winner.Port.Source,
                        winner.Port.Target,
                        winner.Routing,
                        winner.Crossings,
                        winner.Bends,
                        winner.Length
                    )
                    {
                        Searched = winner.Searched,
                    }
                )
            );
            chosenSegments.Add(winner.Points, request.IsResidual);
        }

        var acceptedBaselines = orderedRequests
            .Where(request => request.IsPlanarAccepted && !request.IsSelfLoop)
            .ToDictionary(
                request => request.EdgeId,
                request =>
                    chosen.FirstOrDefault(item => string.Equals(item.Request.EdgeId, request.EdgeId, StringComparison.Ordinal))
                        is var existing
                    && existing.Request is not null
                        ? existing
                        : (request, BaselineRoute(request)),
                StringComparer.Ordinal
            );

        Dictionary<string, (EdgeRouteRequest Request, EdgeRoute Route)>? provisional = null;
        if (!bundleFanIn)
        {
            foreach (var item in chosen)
            {
                if (HasFixedPort(item.Request) || item.Request.Ports.Count < 2)
                    continue;
                provisional ??= new(StringComparer.Ordinal);
                provisional.Add(item.Request.EdgeId, item);
            }
        }
        var stableOrder = provisional is null
            ? null
            : orderedRequests
                .Select((request, order) => (request.EdgeId, Order: order))
                .ToDictionary(item => item.EdgeId, item => item.Order, StringComparer.Ordinal);
        if (corridorMap is not null)
            failures.AddRange(
                PackPolylineRoutes(
                    chosen,
                    corridorMap,
                    orderedObstacles,
                    grown,
                    obstacleIndex,
                    bundleFanIn,
                    ref spatialCandidates
                )
            );
        var laneFailures = SeparateSharedInteriorRoutes(
                chosen,
                orderedObstacles,
                grown,
                obstacleIndex,
                clearance,
                bundleFanIn,
                ref spatialCandidates
            )
            .ToList();
        if (!bundleFanIn)
            RemoveSharedInteriorRoutes(chosen, failures);
        if (provisional is not null && corridorMap is not null)
            RetryRejectedRequests(
                chosen,
                provisional,
                stableOrder!,
                failures,
                corridorMap,
                orderedObstacles,
                grown,
                obstacleIndex,
                clearance,
                ref spatialCandidates
            );
        if (provisional is not null && corridorMap is not null)
            RescorePackedCandidates(
                chosen,
                corridorMap,
                orderedObstacles,
                grown,
                obstacleIndex,
                clearance,
                ref spatialCandidates
            );
        if (provisional is not null && corridorMap is not null)
            laneFailures.AddRange(
                SeparateSharedInteriorRoutes(
                    chosen,
                    orderedObstacles,
                    grown,
                    obstacleIndex,
                    clearance,
                    bundleFanIn,
                    ref spatialCandidates
                )
            );
        failures.AddRange(laneFailures.Select(failure => failure.EdgeId));
        int conflictCandidates = 0;
        var conflictRepair = ResolveAcceptedConflicts(
            chosen,
            failures,
            acceptedBaselines,
            orderedObstacles,
            grown,
            obstacleIndex,
            clearance,
            ref conflictCandidates,
            ref spatialCandidates
        );
        var selfLoopDirections = new Dictionary<(string NodeId, HandleSide Source, HandleSide Target), bool>();
        foreach (var request in deferredSelfLoops)
        {
            EdgePortCandidate port = request
                .Ports.OrderBy(candidate => candidate.Preference)
                .ThenBy(candidate => candidate.Source)
                .ThenBy(candidate => candidate.Target)
                .First();
            int slot = selfLoopSlots[request.EdgeId];
            IReadOnlyList<GraphPoint>? points = null;
            var directionKey = (request.SourceNodeId, port.Source, port.Target);
            bool? selectedClockwise = null;
            for (int candidateSlot = slot; candidateSlot < slot + 12; candidateSlot++)
            {
                IEnumerable<bool> directions = selfLoopDirections.TryGetValue(directionKey, out bool preferred)
                    ? new[] { preferred, !preferred }
                    : new[] { true, false };
                foreach (bool clockwise in directions)
                {
                    IReadOnlyList<GraphPoint> candidate = SelfLoopPoints(request, port, candidateSlot, clearance, clockwise);
                    bool ownVisible = SelfLoopClearsOwnObstacle(candidate, request, port, clearance);
                    bool ordinarilyVisible = IsVisible(
                        candidate,
                        request,
                        orderedObstacles,
                        grown,
                        obstacleIndex,
                        ref spatialCandidates
                    );
                    bool edgeVisible = !chosen.Any(item =>
                        GraphGeometry
                            .PolylineIntersections(candidate, item.Route.Points)
                            .Any(intersection =>
                                intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap
                            )
                    );
                    if (!ownVisible || !ordinarilyVisible || !edgeVisible)
                    {
                        continue;
                    }
                    points = candidate;
                    selectedClockwise = clockwise;
                    break;
                }
                if (points is not null)
                    break;
            }
            if (points is null)
            {
                failures.Add(request.EdgeId);
                directFailures.Add(
                    new UnifiedRouteFailure(
                        request.EdgeId,
                        "No deterministic side-loop slot passed exact obstacle and edge validation.",
                        LocalRound: 0,
                        ExpansionRetried: false
                    )
                );
                continue;
            }
            selfLoopDirections.TryAdd(directionKey, selectedClockwise!.Value);
            chosen.Add(
                (
                    request,
                    new EdgeRoute(
                        request.EdgeId,
                        points,
                        port.Source,
                        port.Target,
                        GraphEdgeRouting.Step,
                        0,
                        CountBends(points),
                        Length(points)
                    )
                )
            );
        }
        foreach (
            string duplicateId in chosen
                .GroupBy(item => item.Request.EdgeId, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .Order(StringComparer.Ordinal)
                .ToList()
        )
        {
            chosen.RemoveAll(item => string.Equals(item.Request.EdgeId, duplicateId, StringComparison.Ordinal));
            failures.Add(duplicateId);
            directFailures.Add(
                new UnifiedRouteFailure(
                    duplicateId,
                    "Duplicate route identity was rejected before publication.",
                    LocalRound: 0,
                    ExpansionRetried: false
                )
            );
        }
        chosen.Sort(CompareRouteOrder);
        IReadOnlyList<UnifiedRouteFailure> failureDetails = laneFailures
            .Where(failure => !acceptedBaselines.ContainsKey(failure.EdgeId))
            .Concat(directFailures.Where(failure => !acceptedBaselines.ContainsKey(failure.EdgeId)))
            .Concat(conflictRepair.Failures)
            .GroupBy(failure => failure.EdgeId, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(failure => failure.EdgeId, StringComparer.Ordinal)
            .ToList();
        UpdateCrossings(chosen);
        int bridgeCandidates = 0;
        IReadOnlyList<GraphBridge> bridges = BuildBridges(chosen, clearance, ref bridgeCandidates);

        clock.Stop();
        var walledIn = failures
            .Distinct(StringComparer.Ordinal)
            .Select(id => requests.First(request => request.EdgeId == id))
            .Where(request => IsWalledIn(request, corridorMap, orderedObstacles))
            .Select(request => request.EdgeId)
            .Order(StringComparer.Ordinal)
            .ToList();
        return new UnifiedRouteResult(
            chosen.Select(item => item.Route).ToList(),
            failures.Count == 0
                ? null
                : $"No valid route for: {string.Join(", ", failures.Distinct().Order(StringComparer.Ordinal))}",
            new UnifiedRouteDiagnostics(spatialCandidates, expansions, conflictRepair.RipUps, clock.ElapsedMilliseconds)
            {
                ComponentExpansionRetries = conflictRepair.ExpansionRetries,
                ConflictCandidates = conflictCandidates,
                BridgeCandidates = bridgeCandidates,
            }
        )
        {
            WalledIn = walledIn,
            Bridges = bridges,
            FailureDetails = failureDetails,
        };
    }

    private static ConflictRepairResult ResolveAcceptedConflicts(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        List<string> failures,
        IReadOnlyDictionary<string, (EdgeRouteRequest Request, EdgeRoute Route)> acceptedBaselines,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float clearance,
        ref int conflictCandidates,
        ref int spatialCandidates
    )
    {
        const int maxRipUpsPerRound = 8;
        const int maxLocalRounds = 2;
        var unresolved = new Dictionary<string, (EdgeRouteRequest Request, EdgeRoute Route, int Round)>(StringComparer.Ordinal);
        foreach (
            var baseline in acceptedBaselines
                .Values.Where(item =>
                    chosen.All(candidate =>
                        !string.Equals(candidate.Request.EdgeId, item.Request.EdgeId, StringComparison.Ordinal)
                    )
                )
                .OrderByDescending(item => item.Request.SemanticPriority)
                .ThenBy(item => item.Request.EdgeId, StringComparer.Ordinal)
        )
        {
            unresolved[baseline.Request.EdgeId] = (baseline.Request, baseline.Route, Round: 1);
        }
        int ripUps = 0;
        for (int round = 1; round <= maxLocalRounds; round++)
        {
            HashSet<string> conflicts = AcceptedConflictIds(chosen, ref conflictCandidates);
            if (conflicts.Count == 0 && unresolved.Count == 0)
                break;

            int removeCount = Math.Min(maxRipUpsPerRound, Math.Max(0, conflicts.Count - 1));
            // Probe exactly the same finite local candidates used by repair. Rip up an edge that
            // demonstrably has somewhere to go before an edge that is boxed in (or authored
            // Straight); when availability is equal, retain the established semantic priority.
            var removalCandidates = chosen
                .Where(item => conflicts.Contains(item.Request.EdgeId))
                .Select(item => (Item: item, HasCandidate: false))
                .ToList();
            for (int candidate = 0; candidate < removalCandidates.Count; candidate++)
            {
                var current = removalCandidates[candidate];
                removalCandidates[candidate] = (
                    current.Item,
                    HasBoundedDetourCandidate(
                        current.Item,
                        chosen,
                        obstacles,
                        grown,
                        obstacleIndex,
                        clearance,
                        ref spatialCandidates
                    )
                );
            }
            var removed = removalCandidates
                .OrderByDescending(candidate => candidate.HasCandidate)
                .ThenBy(candidate => candidate.Item.Request.SemanticPriority)
                .ThenBy(candidate => candidate.Item.Request.EdgeId, StringComparer.Ordinal)
                .Take(removeCount)
                .Select(candidate => candidate.Item)
                .ToList();
            if (removed.Count == 0)
            {
                if (unresolved.Count == 0)
                    break;
            }
            ripUps += removed.Count;
            foreach (var item in removed)
            {
                chosen.RemoveAll(candidate =>
                    string.Equals(candidate.Request.EdgeId, item.Request.EdgeId, StringComparison.Ordinal)
                );
                unresolved.TryAdd(item.Request.EdgeId, (item.Request, item.Route, round));
            }

            var attempts = unresolved
                .Values.OrderByDescending(candidate => candidate.Request.SemanticPriority)
                .ThenBy(candidate => candidate.Request.EdgeId, StringComparer.Ordinal)
                .ToList();
            unresolved.Clear();
            foreach (var item in attempts)
            {
                EdgeRoute? rerouted = TryLocalDetour(
                    item.Request,
                    item.Route,
                    chosen,
                    obstacles,
                    grown,
                    obstacleIndex,
                    clearance,
                    expansion: false,
                    ref spatialCandidates
                );
                if (rerouted is null)
                    unresolved[item.Request.EdgeId] = item;
                else
                {
                    chosen.Add((item.Request, rerouted));
                    failures.RemoveAll(id => string.Equals(id, item.Request.EdgeId, StringComparison.Ordinal));
                }
            }
        }

        HashSet<string> stillConflicting = AcceptedConflictIds(chosen, ref conflictCandidates);
        foreach (var item in chosen.Where(item => stillConflicting.Contains(item.Request.EdgeId)).ToList())
        {
            chosen.RemoveAll(candidate => string.Equals(candidate.Request.EdgeId, item.Request.EdgeId, StringComparison.Ordinal));
            unresolved.TryAdd(item.Request.EdgeId, (item.Request, item.Route, maxLocalRounds));
        }

        int expansionRetries = unresolved.Count == 0 ? 0 : 1;
        if (unresolved.Count > 0)
        {
            var pending = unresolved.Values.ToList();
            unresolved.Clear();
            foreach (
                var item in pending
                    .OrderByDescending(candidate => candidate.Request.SemanticPriority)
                    .ThenBy(candidate => candidate.Request.EdgeId, StringComparer.Ordinal)
            )
            {
                EdgeRoute? rerouted = TryLocalDetour(
                    item.Request,
                    item.Route,
                    chosen,
                    obstacles,
                    grown,
                    obstacleIndex,
                    clearance,
                    expansion: true,
                    ref spatialCandidates
                );
                if (rerouted is null)
                    unresolved[item.Request.EdgeId] = item;
                else
                {
                    chosen.Add((item.Request, rerouted));
                    failures.RemoveAll(id => string.Equals(id, item.Request.EdgeId, StringComparison.Ordinal));
                }
            }
        }

        foreach (string edgeId in AcceptedConflictIds(chosen, ref conflictCandidates))
        {
            int index = chosen.FindIndex(item => string.Equals(item.Request.EdgeId, edgeId, StringComparison.Ordinal));
            if (index < 0)
                continue;
            var item = chosen[index];
            chosen.RemoveAt(index);
            unresolved.TryAdd(edgeId, (item.Request, item.Route, maxLocalRounds));
        }

        var details = unresolved
            .Values.OrderBy(item => item.Round)
            .ThenBy(item => item.Request.SemanticPriority)
            .ThenBy(item => item.Request.EdgeId, StringComparer.Ordinal)
            .Select(item => new UnifiedRouteFailure(
                item.Request.EdgeId,
                "The accepted route remained absent or conflicting after bounded local repair and the component expansion retry.",
                item.Round,
                ExpansionRetried: true
            ))
            .ToList();
        failures.AddRange(details.Select(detail => detail.EdgeId));
        chosen.Sort(CompareRouteOrder);
        return new ConflictRepairResult(details, ripUps, expansionRetries);
    }

    private static bool HasBoundedDetourCandidate(
        (EdgeRouteRequest Request, EdgeRoute Route) item,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float clearance,
        ref int spatialCandidates
    ) =>
        TryLocalDetour(
            item.Request,
            item.Route,
            chosen
                .Where(candidate => !string.Equals(candidate.Request.EdgeId, item.Request.EdgeId, StringComparison.Ordinal))
                .ToList(),
            obstacles,
            grown,
            obstacleIndex,
            clearance,
            expansion: false,
            ref spatialCandidates
        )
            is not null;

    private static EdgeRoute? TryLocalDetour(
        EdgeRouteRequest request,
        EdgeRoute original,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float clearance,
        bool expansion,
        ref int spatialCandidates
    )
    {
        if (request.RequestedRouting == GraphEdgeRouting.Straight || original.Points.Count < 2)
            return null;

        GraphPoint start = original.Points[0];
        GraphPoint end = original.Points[^1];
        float margin = clearance * (expansion ? 4f : 2f);
        float left = grown.Min(rect => rect.X) - margin;
        float right = grown.Max(rect => rect.Right) + margin;
        float top = grown.Min(rect => rect.Y) - margin;
        float bottom = grown.Max(rect => rect.Bottom) + margin;
        IReadOnlyList<IReadOnlyList<GraphPoint>> candidates =
        [
            [start, new GraphPoint(right, start.Y), new GraphPoint(right, end.Y), end],
            [start, new GraphPoint(left, start.Y), new GraphPoint(left, end.Y), end],
            [start, new GraphPoint(start.X, bottom), new GraphPoint(end.X, bottom), end],
            [start, new GraphPoint(start.X, top), new GraphPoint(end.X, top), end],
        ];
        foreach (IReadOnlyList<GraphPoint> candidate in candidates)
        {
            IReadOnlyList<GraphPoint> points = RemoveConsecutiveDuplicates(candidate);
            if (
                !IsVisible(points, request, obstacles, grown, obstacleIndex, ref spatialCandidates)
                || HasAcceptedConflict(request, points, chosen)
                || HasSharedInterior(points, chosen)
            )
                continue;
            return original with
            {
                Points = points,
                Routing = PolylineRouting(request.RequestedRouting),
                Crossings = 0,
                Bends = CountBends(points),
                Length = Length(points),
                Searched = true,
            };
        }
        return null;
    }

    private static EdgeRoute BaselineRoute(EdgeRouteRequest request)
    {
        EdgePortCandidate port = OrderedPorts(request).First();
        GraphPoint source = SourcePoint(request, port.Source);
        GraphPoint target = TargetPoint(request, port.Target);
        IReadOnlyList<GraphPoint> points =
            request.RequestedRouting == GraphEdgeRouting.Straight
                ? [source, target]
                : SmoothStepEdgeRouter.Polyline(new EdgeRouteContext(source, port.Source, target, port.Target));
        return new EdgeRoute(
            request.EdgeId,
            points,
            port.Source,
            port.Target,
            request.RequestedRouting == GraphEdgeRouting.Straight
                ? GraphEdgeRouting.Straight
                : PolylineRouting(request.RequestedRouting),
            0,
            CountBends(points),
            Length(points)
        );
    }

    private static bool HasSharedInterior(
        IReadOnlyList<GraphPoint> points,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen
    ) =>
        chosen
            .SelectMany(item => GraphGeometry.PolylineIntersections(points, item.Route.Points))
            .Any(intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap);

    private static bool HasAcceptedConflict(
        EdgeRouteRequest request,
        IReadOnlyList<GraphPoint> points,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen
    ) =>
        chosen
            .Where(item => item.Request.IsPlanarAccepted && !item.Request.IsResidual)
            .SelectMany(item => GraphGeometry.PolylineIntersections(points, item.Route.Points))
            .Any(intersection => intersection.Kind is SegmentIntersectionKind.Proper or SegmentIntersectionKind.CollinearOverlap);

    private static int CompareRouteOrder(
        (EdgeRouteRequest Request, EdgeRoute Route) left,
        (EdgeRouteRequest Request, EdgeRoute Route) right
    )
    {
        int residual = left.Request.IsResidual.CompareTo(right.Request.IsResidual);
        if (residual != 0)
            return residual;
        int priority = right.Request.SemanticPriority.CompareTo(left.Request.SemanticPriority);
        return priority != 0 ? priority : StringComparer.Ordinal.Compare(left.Request.EdgeId, right.Request.EdgeId);
    }

    private static HashSet<string> AcceptedConflictIds(
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        ref int candidateCount
    )
    {
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        var index = new GraphSpatialIndex<IndexedSegment>(IndexCellSize);
        for (int route = 0; route < chosen.Count; route++)
        {
            if (chosen[route].Request.IsResidual || !chosen[route].Request.IsPlanarAccepted)
                continue;
            IReadOnlyList<GraphPoint> points = chosen[route].Route.Points;
            for (int segment = 1; segment < points.Count; segment++)
            {
                var current = new IndexedSegment(route, points[segment - 1], points[segment]);
                IReadOnlyList<IndexedSegment> candidates = index.QuerySparse(SegmentBounds(current.A, current.B));
                candidateCount += candidates.Count;
                foreach (var previous in candidates)
                {
                    if (
                        previous.Route == route
                        || GraphGeometry.IntersectSegments(previous.A, previous.B, current.A, current.B)
                            != SegmentIntersectionKind.Proper
                    )
                        continue;
                    conflicts.Add(chosen[previous.Route].Request.EdgeId);
                    conflicts.Add(chosen[route].Request.EdgeId);
                }
                index.Add(current, SegmentBounds(current.A, current.B));
            }
        }

        return conflicts;
    }

    private sealed record ConflictRepairResult(IReadOnlyList<UnifiedRouteFailure> Failures, int RipUps, int ExpansionRetries);

    internal static IReadOnlyList<GraphBridge> BuildBridges(
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        float radius,
        ref int candidateCount
    )
    {
        if (!chosen.Any(item => item.Request.IsResidual))
            return [];
        var bridges = new List<GraphBridge>();
        var seen = new HashSet<(string Over, string Under, ExactContactIdentity Identity)>();
        var index = new GraphSpatialIndex<IndexedSegment>(IndexCellSize);
        for (int route = 0; route < chosen.Count; route++)
        {
            IReadOnlyList<GraphPoint> points = chosen[route].Route.Points;
            for (int segment = 1; segment < points.Count; segment++)
            {
                var current = new IndexedSegment(route, points[segment - 1], points[segment]);
                IReadOnlyList<IndexedSegment> candidates = index.QuerySparse(SegmentBounds(current.A, current.B));
                candidateCount += candidates.Count;
                foreach (var previous in candidates)
                {
                    if (previous.Route == route)
                        continue;
                    var left = chosen[previous.Route];
                    var right = chosen[route];
                    if (
                        (!left.Request.IsResidual && !right.Request.IsResidual)
                        || GraphGeometry.IntersectSegments(previous.A, previous.B, current.A, current.B)
                            != SegmentIntersectionKind.Proper
                    )
                        continue;
                    var over = CompareBridgePriority(left.Request, right.Request) <= 0 ? left : right;
                    var under = string.Equals(over.Request.EdgeId, left.Request.EdgeId, StringComparison.Ordinal) ? right : left;
                    GraphContact contact = GraphGeometry.Contact(
                        previous.A,
                        previous.B,
                        current.A,
                        current.B,
                        SegmentIntersectionKind.Proper
                    );
                    if (!seen.Add((over.Request.EdgeId, under.Request.EdgeId, contact.Identity)))
                        continue;
                    bridges.Add(new GraphBridge(over.Request.EdgeId, under.Request.EdgeId, contact.At, radius));
                }
                index.Add(current, SegmentBounds(current.A, current.B));
            }
        }

        return bridges
            .OrderBy(bridge => bridge.OverEdgeId, StringComparer.Ordinal)
            .ThenBy(bridge => bridge.UnderEdgeId, StringComparer.Ordinal)
            .ThenBy(bridge => bridge.At.X)
            .ThenBy(bridge => bridge.At.Y)
            .ToList();
    }

    private static int CompareBridgePriority(EdgeRouteRequest left, EdgeRouteRequest right)
    {
        int priority = right.SemanticPriority.CompareTo(left.SemanticPriority);
        return priority != 0 ? priority : StringComparer.Ordinal.Compare(left.EdgeId, right.EdgeId);
    }

    private static bool SamePoint(GraphPoint left, GraphPoint right) =>
        MathF.Abs(left.X - right.X) <= GraphGeometry.Epsilon && MathF.Abs(left.Y - right.Y) <= GraphGeometry.Epsilon;

    private static bool IsWalledIn(EdgeRouteRequest request, CorridorMap? map, IReadOnlyList<GraphRect> obstacles)
    {
        if (request.RequestedRouting == GraphEdgeRouting.Straight || map is null)
            return false;
        int sourceObstacle = IndexOf(obstacles, request.SourceObstacle);
        int targetObstacle = IndexOf(obstacles, request.TargetObstacle);
        if (sourceObstacle < 0 || targetObstacle < 0)
            return true;
        foreach (var port in request.Ports)
        {
            GraphPoint source = SourcePoint(request, port.Source);
            GraphPoint target = TargetPoint(request, port.Target);
            if (map.PortCell(source, port.Source, sourceObstacle) >= 0 && map.PortCell(target, port.Target, targetObstacle) >= 0)
                return false;
        }
        return true;
    }

    private static IEnumerable<EdgePortCandidate> OrderedPorts(EdgeRouteRequest request)
    {
        GraphPoint source = Centre(request.SourceObstacle);
        GraphPoint target = Centre(request.TargetObstacle);
        HandleSide geometricSource = DominantSide(target.X - source.X, target.Y - source.Y);
        HandleSide geometricTarget = Opposite(geometricSource);
        return request
            .Ports.OrderBy(port => port.Preference)
            .ThenBy(port => (port.Source == geometricSource ? 0 : 1) + (port.Target == geometricTarget ? 0 : 1))
            .ThenBy(port => port.Source)
            .ThenBy(port => port.Target);
    }

    private static void Consider(
        Candidate candidate,
        EdgeRouteRequest request,
        RouteSegmentIndex chosenSegments,
        ref Candidate? best
    )
    {
        var (disallowedCrossings, crossings, overlaps) = chosenSegments.Tally(candidate.Points, request.IsResidual);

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
        ref int spatialCandidates
    )
    {
        var requests = new List<CorridorRouter.Request>();
        var requestedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in chosen)
        {
            if (item.Route.Routing == GraphEdgeRouting.Straight || item.Request.IsSelfLoop)
                continue;

            int sourceObstacle = IndexOf(obstacles, item.Request.SourceObstacle);
            int targetObstacle = IndexOf(obstacles, item.Request.TargetObstacle);
            if (sourceObstacle < 0 || targetObstacle < 0)
                continue;
            requestedIds.Add(item.Request.EdgeId);
            requests.Add(
                new CorridorRouter.Request(
                    item.Request.EdgeId,
                    SourcePoint(item.Request, item.Route.SourceSide),
                    item.Route.SourceSide,
                    sourceObstacle,
                    TargetPoint(item.Request, item.Route.TargetSide),
                    item.Route.TargetSide,
                    targetObstacle
                )
                {
                    Order = requests.Count,
                }
            );
        }

        if (requests.Count == 0)
            return [];

        var packed = CorridorRouter
            .Compute(map, requests, bundleFanIn)
            .Routes.Where(route => !route.Occluded)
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
            chosen[i] = (
                item.Request,
                item.Route with
                {
                    Points = route.Points,
                    Bends = CountBends(route.Points),
                    Length = Length(route.Points),
                    Searched = route.Searched,
                }
            );
        }

        return failures;
    }

    private static void RemoveSharedInteriorRoutes(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        List<string> failures
    )
    {
        for (int candidate = 1; candidate < chosen.Count; )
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

    /// <summary>
    /// The corridor packer is allowed to discover the same conceptual channel for several edges,
    /// but accepted routes never retain the same interior segment. Stable edge ids allocate lanes
    /// around the shared centreline; only the authored endpoint itself remains shared.
    /// </summary>
    private static IReadOnlyList<UnifiedRouteFailure> SeparateSharedInteriorRoutes(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float laneSpacing,
        bool bundleFanIn,
        ref int spatialCandidates
    )
    {
        if (chosen.Count < 2)
            return [];

        var rejected = new Dictionary<string, UnifiedRouteFailure>(StringComparer.Ordinal);
        var edgeIndex = new GraphSpatialIndex<IndexedSegment>(IndexCellSize);
        for (int route = 0; route < chosen.Count; route++)
        {
            IReadOnlyList<GraphPoint> routePoints = chosen[route].Route.Points;
            for (int segment = 1; segment < routePoints.Count; segment++)
                edgeIndex.Add(
                    new IndexedSegment(route, routePoints[segment - 1], routePoints[segment]),
                    SegmentBounds(routePoints[segment - 1], routePoints[segment])
                );
        }

        var adjacent = Enumerable.Range(0, chosen.Count).Select(_ => new List<int>()).ToArray();
        var candidatePairs = new HashSet<(int First, int Second)>();
        if (bundleFanIn)
        {
            for (int first = 0; first < chosen.Count; first++)
            for (int second = first + 1; second < chosen.Count; second++)
                candidatePairs.Add((first, second));
        }
        else
        {
            var byId = chosen
                .Select((item, index) => (item.Request.EdgeId, Index: index))
                .ToDictionary(item => item.EdgeId, item => item.Index, StringComparer.Ordinal);
            for (int first = 0; first < chosen.Count; first++)
            {
                foreach (string peerId in chosen[first].Request.ParallelEdgeIds)
                    if (byId.TryGetValue(peerId, out int second) && first != second)
                        candidatePairs.Add(first < second ? (first, second) : (second, first));
            }
            foreach (
                var endpointGroup in chosen
                    .SelectMany(
                        (item, index) =>
                            new[]
                            {
                                (NodeId: item.Request.SourceNodeId, Index: index),
                                (NodeId: item.Request.TargetNodeId, Index: index),
                            }
                    )
                    .GroupBy(item => item.NodeId, StringComparer.Ordinal)
            )
            {
                int[] indices = endpointGroup.Select(item => item.Index).Distinct().Order().ToArray();
                for (int first = 0; first < indices.Length; first++)
                for (int second = first + 1; second < indices.Length; second++)
                    candidatePairs.Add((indices[first], indices[second]));
            }
        }

        foreach (var (first, second) in candidatePairs.OrderBy(pair => pair.First).ThenBy(pair => pair.Second))
        {
            bool metadataParallel =
                chosen[first].Request.ParallelEdgeIds.Contains(chosen[second].Request.EdgeId, StringComparer.Ordinal)
                || chosen[second].Request.ParallelEdgeIds.Contains(chosen[first].Request.EdgeId, StringComparer.Ordinal);
            bool sharedInterior = GraphGeometry
                .PolylineIntersections(chosen[first].Route.Points, chosen[second].Route.Points)
                .Any(intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap);
            bool ownsLaneFanOut =
                metadataParallel
                || bundleFanIn
                || (sharedInterior && (HasFixedPort(chosen[first].Request) || HasFixedPort(chosen[second].Request)));
            if (!ownsLaneFanOut || !sharedInterior)
                continue;
            adjacent[first].Add(second);
            adjacent[second].Add(first);
        }

        var visited = new bool[chosen.Count];
        for (int seed = 0; seed < chosen.Count; seed++)
        {
            if (visited[seed] || adjacent[seed].Count == 0)
                continue;
            var component = new List<int>();
            var pending = new Stack<int>();
            pending.Push(seed);
            visited[seed] = true;
            while (pending.Count > 0)
            {
                int current = pending.Pop();
                component.Add(current);
                foreach (int next in adjacent[current])
                {
                    if (visited[next])
                        continue;
                    visited[next] = true;
                    pending.Push(next);
                }
            }

            component.Sort(
                (left, right) =>
                {
                    int residual = chosen[left].Request.IsResidual.CompareTo(chosen[right].Request.IsResidual);
                    if (residual != 0)
                        return residual;
                    int priority = chosen[right].Request.SemanticPriority.CompareTo(chosen[left].Request.SemanticPriority);
                    return priority != 0
                        ? priority
                        : StringComparer.Ordinal.Compare(chosen[left].Request.EdgeId, chosen[right].Request.EdgeId);
                }
            );
            for (int lane = 0; lane < component.Count; lane++)
            {
                int index = component[lane];
                float offset = lane == 0 ? 0f : (((lane + 1) / 2) * laneSpacing) * (lane % 2 == 1 ? 1f : -1f);
                EdgeRoute selectedRoute = chosen[index].Route;
                IReadOnlyList<GraphPoint>? points = null;
                if (MathF.Abs(offset) <= GraphGeometry.Epsilon)
                    points = chosen[index].Route.Points;
                else
                {
                    float direction = MathF.Sign(offset);
                    float magnitude = MathF.Abs(offset);
                    foreach (
                        float alternate in Enumerable
                            .Range(0, 2)
                            .SelectMany(step =>
                                new[]
                                {
                                    direction * (magnitude + (step * laneSpacing)),
                                    -direction * (magnitude + (step * laneSpacing)),
                                }
                            )
                            .Concat(new[] { direction * 0.5f, -direction * 0.5f, direction, -direction })
                    )
                    {
                        IReadOnlyList<GraphPoint> candidate = OffsetInterior(chosen[index].Route.Points, alternate, laneSpacing);
                        if (
                            IsLaneGeometryValid(
                                index,
                                candidate,
                                chosen,
                                edgeIndex,
                                obstacles,
                                grown,
                                obstacleIndex,
                                ref spatialCandidates
                            )
                        )
                        {
                            points = candidate;
                            break;
                        }
                    }
                }
                if (points is null)
                {
                    EdgeRoute? detour = TryLocalDetour(
                        chosen[index].Request,
                        chosen[index].Route,
                        chosen.Where((_, route) => route != index).ToList(),
                        obstacles,
                        grown,
                        obstacleIndex,
                        laneSpacing,
                        expansion: false,
                        ref spatialCandidates
                    );
                    if (
                        detour is not null
                        && IsLaneGeometryValid(
                            index,
                            detour.Points,
                            chosen,
                            edgeIndex,
                            obstacles,
                            grown,
                            obstacleIndex,
                            ref spatialCandidates
                        )
                    )
                    {
                        selectedRoute = detour;
                        points = detour.Points;
                    }
                }
                if (points is null)
                {
                    rejected.TryAdd(
                        chosen[index].Request.EdgeId,
                        new UnifiedRouteFailure(
                            chosen[index].Request.EdgeId,
                            "The deterministic lane offset failed exact obstacle or edge validation.",
                            LocalRound: 0,
                            ExpansionRetried: false
                        )
                    );
                    continue;
                }
                chosen[index] = (
                    chosen[index].Request,
                    selectedRoute with
                    {
                        Points = points,
                        Bends = CountBends(points),
                        Length = Length(points),
                    }
                );
                for (int segment = 1; segment < points.Count; segment++)
                    edgeIndex.Add(
                        new IndexedSegment(index, points[segment - 1], points[segment]),
                        SegmentBounds(points[segment - 1], points[segment])
                    );
            }
        }

        if (rejected.Count > 0)
            chosen.RemoveAll(item => rejected.ContainsKey(item.Request.EdgeId));
        return rejected.Values.OrderBy(failure => failure.EdgeId, StringComparer.Ordinal).ToList();
    }

    private static bool IsLaneGeometryValid(
        int routeIndex,
        IReadOnlyList<GraphPoint> points,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        GraphSpatialIndex<IndexedSegment> edgeIndex,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        ref int spatialCandidates
    )
    {
        EdgeRouteRequest request = chosen[routeIndex].Request;
        if (!IsVisible(points, request, obstacles, grown, obstacleIndex, ref spatialCandidates))
            return false;

        for (int segment = 1; segment < points.Count; segment++)
        {
            GraphPoint a = points[segment - 1];
            GraphPoint b = points[segment];
            IReadOnlyList<IndexedSegment> candidates = edgeIndex.QuerySparse(SegmentBounds(a, b));
            spatialCandidates += candidates.Count;
            foreach (var other in candidates)
            {
                if (other.Route == routeIndex)
                    continue;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(a, b, other.A, other.B);
                if (kind == SegmentIntersectionKind.CollinearOverlap)
                    return false;
                if (
                    kind == SegmentIntersectionKind.Proper
                    && request.IsPlanarAccepted
                    && chosen[other.Route].Request.IsPlanarAccepted
                    && !request.IsResidual
                    && !chosen[other.Route].Request.IsResidual
                )
                    return false;
            }
        }
        return true;
    }

    private static IReadOnlyList<GraphPoint> OffsetInterior(IReadOnlyList<GraphPoint> points, float offset, float laneSpacing)
    {
        if (MathF.Abs(offset) <= GraphGeometry.Epsilon || points.Count < 2)
            return points;

        GraphPoint start = points[0];
        GraphPoint end = points[^1];
        float dx = end.X - start.X;
        float dy = end.Y - start.Y;
        float length = MathF.Sqrt((dx * dx) + (dy * dy));
        if (length <= GraphGeometry.Epsilon)
            return points;

        float canonicalSign = start.X < end.X || (start.X == end.X && start.Y <= end.Y) ? 1f : -1f;
        float normalX = (-dy / length) * canonicalSign;
        float normalY = (dx / length) * canonicalSign;
        float inset = MathF.Min(MathF.Max(laneSpacing, 0.5f), length / 4f);
        float alongX = dx / length;
        float alongY = dy / length;
        var shifted = new List<GraphPoint>(points.Count + 2) { start };
        shifted.Add(
            new GraphPoint(start.X + (alongX * inset) + (normalX * offset), start.Y + (alongY * inset) + (normalY * offset))
        );
        for (int i = 1; i < points.Count - 1; i++)
        {
            shifted.Add(new GraphPoint(points[i].X + (normalX * offset), points[i].Y + (normalY * offset)));
        }
        shifted.Add(new GraphPoint(end.X - (alongX * inset) + (normalX * offset), end.Y - (alongY * inset) + (normalY * offset)));
        shifted.Add(end);
        return RemoveConsecutiveDuplicates(shifted);
    }

    private static IReadOnlyList<GraphPoint> RemoveConsecutiveDuplicates(IReadOnlyList<GraphPoint> points)
    {
        var distinct = new List<GraphPoint>(points.Count);
        foreach (var point in points)
        {
            if (distinct.Count == 0 || distinct[^1] != point)
                distinct.Add(point);
        }
        return distinct;
    }

    private static void RetryRejectedRequests(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        IReadOnlyDictionary<string, (EdgeRouteRequest Request, EdgeRoute Route)> provisional,
        IReadOnlyDictionary<string, int> stableOrder,
        List<string> failures,
        CorridorMap map,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float clearance,
        ref int spatialCandidates
    )
    {
        foreach (string edgeId in failures.Distinct(StringComparer.Ordinal).ToList())
        {
            if (!provisional.TryGetValue(edgeId, out var rejected) || HasFixedPort(rejected.Request))
                continue;

            var remaining = rejected
                .Request.Ports.Where(port => port.Source != rejected.Route.SourceSide || port.Target != rejected.Route.TargetSide)
                .ToList();
            while (remaining.Count > 0)
            {
                var retryRequest = rejected.Request with { Ports = remaining };
                var singleton = Compute([retryRequest], obstacles, clearance);
                if (singleton.Routes.Count == 0)
                    break;
                EdgeRoute trial = singleton.Routes[0];
                var trialBatch = chosen.ToList();
                int originalOrder = stableOrder[edgeId];
                int insertion = trialBatch.FindIndex(item => stableOrder[item.Request.EdgeId] > originalOrder);
                if (insertion < 0)
                    trialBatch.Add((rejected.Request, trial));
                else
                    trialBatch.Insert(insertion, (rejected.Request, trial));
                var packFailures = PackPolylineRoutes(
                    trialBatch,
                    map,
                    obstacles,
                    grown,
                    obstacleIndex,
                    bundleFanIn: false,
                    ref spatialCandidates
                );
                var packedTrial = trialBatch.FirstOrDefault(item => item.Request.EdgeId == edgeId);
                bool retained =
                    packedTrial.Request is not null
                    && !packFailures.Contains(edgeId, StringComparer.Ordinal)
                    && !SharesInterior(packedTrial.Route, trialBatch, edgeId);
                if (retained)
                {
                    chosen.Clear();
                    chosen.AddRange(trialBatch);
                    failures.RemoveAll(id => string.Equals(id, edgeId, StringComparison.Ordinal));
                    break;
                }

                remaining.RemoveAll(port => port.Source == trial.SourceSide && port.Target == trial.TargetSide);
            }
        }
    }

    private static bool SharesInterior(
        EdgeRoute candidate,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> routes,
        string candidateId
    ) =>
        routes
            .Where(item => !string.Equals(item.Request.EdgeId, candidateId, StringComparison.Ordinal))
            .SelectMany(item => GraphGeometry.PolylineIntersections(item.Route.Points, candidate.Points))
            .Any(intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap);

    private static void RescorePackedCandidates(
        List<(EdgeRouteRequest Request, EdgeRoute Route)> chosen,
        CorridorMap map,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        float clearance,
        ref int spatialCandidates
    )
    {
        for (int index = 0; index < chosen.Count; index++)
        {
            var current = chosen[index];
            if (HasFixedPort(current.Request) || current.Request.Ports.Count < 2)
                continue;

            var bestBatch = chosen.ToList();
            FinalScore bestScore = ScoreFinal(current.Request, current.Route, bestBatch);
            foreach (var port in OrderedPorts(current.Request))
            {
                if (port.Source == current.Route.SourceSide && port.Target == current.Route.TargetSide)
                    continue;
                var forced = current.Request with { Ports = [port] };
                var singleton = Compute([forced], obstacles, clearance);
                if (singleton.Routes.Count == 0)
                    continue;

                var trialBatch = chosen.ToList();
                trialBatch[index] = (current.Request, singleton.Routes[0]);
                var packFailures = PackPolylineRoutes(
                    trialBatch,
                    map,
                    obstacles,
                    grown,
                    obstacleIndex,
                    bundleFanIn: false,
                    ref spatialCandidates
                );
                if (packFailures.Count > 0)
                    continue;
                var packed = trialBatch.First(item => item.Request.EdgeId == current.Request.EdgeId).Route;
                if (SharesInterior(packed, trialBatch, current.Request.EdgeId))
                    continue;
                FinalScore score = ScoreFinal(current.Request, packed, trialBatch);
                if (score.CompareTo(bestScore) >= 0)
                    continue;
                bestScore = score;
                bestBatch = trialBatch;
            }

            chosen.Clear();
            chosen.AddRange(bestBatch);
        }
    }

    private static FinalScore ScoreFinal(
        EdgeRouteRequest request,
        EdgeRoute route,
        IReadOnlyList<(EdgeRouteRequest Request, EdgeRoute Route)> routes
    )
    {
        int disallowed = 0;
        int overlaps = 0;
        int crossings = 0;
        foreach (var other in routes)
        {
            if (string.Equals(other.Request.EdgeId, request.EdgeId, StringComparison.Ordinal))
                continue;
            foreach (var (_, _, kind) in GraphGeometry.PolylineIntersections(route.Points, other.Route.Points))
            {
                if (kind == SegmentIntersectionKind.Proper)
                {
                    crossings++;
                    if (!request.IsResidual && !other.Request.IsResidual)
                        disallowed++;
                }
                else if (kind is not (SegmentIntersectionKind.None or SegmentIntersectionKind.SharedEndpoint))
                {
                    overlaps++;
                }
            }
        }

        int preference = request
            .Ports.Where(port => port.Source == route.SourceSide && port.Target == route.TargetSide)
            .Select(port => port.Preference)
            .DefaultIfEmpty(int.MaxValue)
            .Min();
        return new FinalScore(
            disallowed,
            overlaps,
            crossings,
            route.Bends,
            route.Length,
            preference,
            route.SourceSide,
            route.TargetSide
        );
    }

    private static bool HasFixedPort(EdgeRouteRequest request) =>
        (request.SourcePort is not null && !request.SourcePortIsCyclic)
        || (request.TargetPort is not null && !request.TargetPortIsCyclic);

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
                foreach (var previous in index.QuerySparse(bounds))
                {
                    if (
                        previous.Route == i
                        || GraphGeometry.IntersectSegments(previous.A, previous.B, a, b) != SegmentIntersectionKind.Proper
                    )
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

    private static GraphRect SegmentBounds(GraphPoint a, GraphPoint b) =>
        new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y));

    private static bool IsVisible(
        IReadOnlyList<GraphPoint> points,
        EdgeRouteRequest request,
        IReadOnlyList<GraphRect> obstacles,
        IReadOnlyList<GraphRect> grown,
        GraphSpatialIndex<int> obstacleIndex,
        ref int spatialCandidates
    )
    {
        for (int i = 1; i < points.Count; i++)
        {
            GraphPoint a = points[i - 1];
            GraphPoint b = points[i];
            var bounds = new GraphRect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y));
            var candidates = obstacleIndex.QuerySparse(bounds);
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

    private static GraphPoint Port(GraphRect rect, HandleSide side) =>
        side switch
        {
            HandleSide.Left => new GraphPoint(rect.X, rect.Y + (rect.Height / 2f)),
            HandleSide.Right => new GraphPoint(rect.Right, rect.Y + (rect.Height / 2f)),
            HandleSide.Top => new GraphPoint(rect.X + (rect.Width / 2f), rect.Y),
            _ => new GraphPoint(rect.X + (rect.Width / 2f), rect.Bottom),
        };

    private static GraphPoint SourcePoint(EdgeRouteRequest request, HandleSide side) =>
        request.SourcePort
        ?? (
            request.SourcePorts is not null && request.SourcePorts.TryGetValue(side, out var exact)
                ? exact
                : Port(request.SourceObstacle, side)
        );

    private static IReadOnlyList<GraphPoint> SelfLoopPoints(
        EdgeRouteRequest request,
        EdgePortCandidate port,
        int slot,
        float clearance,
        bool clockwise
    )
    {
        GraphPoint source = SourcePoint(request, port.Source);
        GraphPoint target = TargetPoint(request, port.Target);
        float padding = clearance * (1f + (1f / (slot + 1f)));
        float fan = clearance * (slot / (slot + 1f));
        int direction = clockwise ? 1 : -1;
        GraphPoint sourceNormal = Normal(port.Source);
        GraphPoint targetNormal = Normal(port.Target);
        GraphPoint sourceTangent = ClockwiseTangent(port.Source);
        GraphPoint targetTangent = ClockwiseTangent(port.Target);
        if (port.Source == port.Target)
        {
            if (slot == 0)
            {
                float slotZeroSpan = clearance / 2f;
                return RemoveConsecutiveDuplicates([
                    source,
                    Add(source, sourceNormal, clearance, sourceTangent, direction * slotZeroSpan),
                    Add(source, sourceNormal, padding, sourceTangent, direction * slotZeroSpan),
                    Add(target, targetNormal, padding, targetTangent, direction * padding),
                    Add(target, targetNormal, clearance, targetTangent, direction * padding),
                    target,
                ]);
            }

            float angularInset = 0.5f / (slot + 1f);
            float innerNearSpan = padding * (1f - angularInset);
            float farSpan = padding * (1f + angularInset);
            return RemoveConsecutiveDuplicates([
                source,
                Add(source, sourceNormal, clearance, sourceTangent, direction * innerNearSpan),
                Add(source, sourceNormal, padding, sourceTangent, direction * innerNearSpan),
                Add(target, targetNormal, padding, targetTangent, direction * farSpan),
                Add(target, targetNormal, clearance, targetTangent, direction * farSpan),
                target,
            ]);
        }
        GraphPoint sourceOuter = Add(source, sourceNormal, padding, sourceTangent, direction * fan);
        GraphPoint targetOuter = Add(target, targetNormal, padding, targetTangent, -direction * fan);
        var points = new List<GraphPoint> { source };
        if (slot > 0)
            points.Add(Add(source, sourceNormal, clearance, sourceTangent, direction * fan));
        points.Add(sourceOuter);

        float left = request.SourceObstacle.X - padding;
        float top = request.SourceObstacle.Y - padding;
        float right = request.SourceObstacle.Right + padding;
        float bottom = request.SourceObstacle.Bottom + padding;
        int current = SideIndex(port.Source);
        int targetSide = SideIndex(port.Target);
        int steps =
            current == targetSide ? 4
            : clockwise ? (targetSide - current + 4) % 4
            : (current - targetSide + 4) % 4;
        for (int step = 0; step < steps; step++)
        {
            points.Add(BoundaryCorner(current, clockwise, left, top, right, bottom));
            current = (current + direction + 4) % 4;
        }
        points.Add(targetOuter);
        if (slot > 0)
            points.Add(Add(target, targetNormal, clearance, targetTangent, -direction * fan));
        points.Add(target);
        return RemoveConsecutiveDuplicates(points);
    }

    private static bool SelfLoopClearsOwnObstacle(
        IReadOnlyList<GraphPoint> points,
        EdgeRouteRequest request,
        EdgePortCandidate port,
        float clearance
    )
    {
        if (points.Count < 3)
            return false;
        GraphPoint sourceDelta = new(points[1].X - points[0].X, points[1].Y - points[0].Y);
        GraphPoint targetDelta = new(points[^2].X - points[^1].X, points[^2].Y - points[^1].Y);
        if (
            Dot(sourceDelta, Normal(port.Source)) <= GraphGeometry.Epsilon
            || Dot(targetDelta, Normal(port.Target)) <= GraphGeometry.Epsilon
        )
        {
            return false;
        }

        if (
            SegmentEntersRectInterior(points[0], points[1], request.SourceObstacle)
            || SegmentEntersRectInterior(points[^2], points[^1], request.SourceObstacle)
        )
        {
            return false;
        }
        GraphRect grownObstacle = Grow(request.SourceObstacle, clearance);
        for (int segment = 2; segment < points.Count - 1; segment++)
        {
            if (SegmentEntersRectInterior(points[segment - 1], points[segment], grownObstacle))
                return false;
        }
        return true;
    }

    private static bool SegmentEntersRectInterior(GraphPoint a, GraphPoint b, GraphRect rect)
    {
        float minimumX = MathF.Min(rect.X, rect.Right) + GraphGeometry.Epsilon;
        float maximumX = MathF.Max(rect.X, rect.Right) - GraphGeometry.Epsilon;
        float minimumY = MathF.Min(rect.Y, rect.Bottom) + GraphGeometry.Epsilon;
        float maximumY = MathF.Max(rect.Y, rect.Bottom) - GraphGeometry.Epsilon;
        float entry = 0f;
        float exit = 1f;
        return ClipOpenInterior(a.X, b.X - a.X, minimumX, maximumX, ref entry, ref exit)
            && ClipOpenInterior(a.Y, b.Y - a.Y, minimumY, maximumY, ref entry, ref exit)
            && entry < exit;
    }

    private static bool ClipOpenInterior(float origin, float delta, float minimum, float maximum, ref float entry, ref float exit)
    {
        if (MathF.Abs(delta) <= GraphGeometry.Epsilon)
            return origin > minimum && origin < maximum;
        float near = (minimum - origin) / delta;
        float far = (maximum - origin) / delta;
        if (near > far)
            (near, far) = (far, near);
        entry = MathF.Max(entry, near);
        exit = MathF.Min(exit, far);
        return entry < exit;
    }

    private static GraphPoint Add(
        GraphPoint point,
        GraphPoint normal,
        float normalDistance,
        GraphPoint tangent,
        float tangentDistance
    ) =>
        new(
            point.X + (normal.X * normalDistance) + (tangent.X * tangentDistance),
            point.Y + (normal.Y * normalDistance) + (tangent.Y * tangentDistance)
        );

    private static float Dot(GraphPoint left, GraphPoint right) => (left.X * right.X) + (left.Y * right.Y);

    private static int SideIndex(HandleSide side) =>
        side switch
        {
            HandleSide.Top => 0,
            HandleSide.Right => 1,
            HandleSide.Bottom => 2,
            _ => 3,
        };

    private static GraphPoint ClockwiseTangent(HandleSide side) =>
        side switch
        {
            HandleSide.Top => new GraphPoint(1f, 0f),
            HandleSide.Right => new GraphPoint(0f, 1f),
            HandleSide.Bottom => new GraphPoint(-1f, 0f),
            _ => new GraphPoint(0f, -1f),
        };

    private static GraphPoint BoundaryCorner(int side, bool clockwise, float left, float top, float right, float bottom) =>
        (side, clockwise) switch
        {
            (0, true) or (1, false) => new GraphPoint(right, top),
            (1, true) or (2, false) => new GraphPoint(right, bottom),
            (2, true) or (3, false) => new GraphPoint(left, bottom),
            _ => new GraphPoint(left, top),
        };

    private static GraphPoint TargetPoint(EdgeRouteRequest request, HandleSide side) =>
        request.TargetPort
        ?? (
            request.TargetPorts is not null && request.TargetPorts.TryGetValue(side, out var exact)
                ? exact
                : Port(request.TargetObstacle, side)
        );

    private static GraphPoint Centre(GraphRect rect) => new(rect.X + (rect.Width / 2f), rect.Y + (rect.Height / 2f));

    private static GraphPoint Normal(HandleSide side) =>
        side switch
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

    private static HandleSide Opposite(HandleSide side) =>
        side switch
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
        float Length = 0f
    );

    private readonly record struct IndexedSegment(int Route, GraphPoint A, GraphPoint B);

    private readonly record struct FinalScore(
        int DisallowedCrossings,
        int Overlaps,
        int Crossings,
        int Bends,
        float Length,
        int Preference,
        HandleSide SourceSide,
        HandleSide TargetSide
    ) : IComparable<FinalScore>
    {
        public int CompareTo(FinalScore other)
        {
            int comparison = DisallowedCrossings.CompareTo(other.DisallowedCrossings);
            if (comparison != 0)
                return comparison;
            comparison = Overlaps.CompareTo(other.Overlaps);
            if (comparison != 0)
                return comparison;
            comparison = Crossings.CompareTo(other.Crossings);
            if (comparison != 0)
                return comparison;
            comparison = Bends.CompareTo(other.Bends);
            if (comparison != 0)
                return comparison;
            comparison = Length.CompareTo(other.Length);
            if (comparison != 0)
                return comparison;
            comparison = Preference.CompareTo(other.Preference);
            if (comparison != 0)
                return comparison;
            comparison = SourceSide.CompareTo(other.SourceSide);
            return comparison != 0 ? comparison : TargetSide.CompareTo(other.TargetSide);
        }
    }
}

/// <summary>Chosen-route segments in a uniform grid, so scoring a candidate polyline visits only
/// nearby segments instead of every segment of every chosen route. Valid only while routes are
/// appended: the selection phase adds, the later rewrite passes do not use it.</summary>
internal sealed class RouteSegmentIndex(float cellSize)
{
    private readonly GraphSpatialIndex<(GraphPoint A, GraphPoint B, bool Residual)> segments = new(cellSize);

    public void Add(IReadOnlyList<GraphPoint> points, bool isResidual)
    {
        for (int i = 1; i < points.Count; i++)
            segments.Add((points[i - 1], points[i], isResidual), Bounds(points[i - 1], points[i]));
    }

    public (int Disallowed, int Crossings, int Overlaps) Tally(IReadOnlyList<GraphPoint> points, bool candidateIsResidual)
    {
        int disallowed = 0,
            crossings = 0,
            overlaps = 0;
        for (int i = 1; i < points.Count; i++)
        {
            foreach (var (a, b, residual) in segments.Query(Bounds(points[i - 1], points[i])))
            {
                switch (GraphGeometry.IntersectSegments(points[i - 1], points[i], a, b))
                {
                    case SegmentIntersectionKind.None:
                    case SegmentIntersectionKind.SharedEndpoint:
                        break;
                    case SegmentIntersectionKind.Proper:
                        crossings++;
                        if (!candidateIsResidual && !residual)
                            disallowed++;
                        break;
                    default:
                        overlaps++;
                        break;
                }
            }
        }

        return (disallowed, crossings, overlaps);
    }

    public bool AnyProperOrOverlap(IReadOnlyList<GraphPoint> points)
    {
        for (int i = 1; i < points.Count; i++)
        {
            foreach (var (a, b, _) in segments.Query(Bounds(points[i - 1], points[i])))
            {
                if (
                    GraphGeometry.IntersectSegments(points[i - 1], points[i], a, b)
                    is SegmentIntersectionKind.Proper
                        or SegmentIntersectionKind.CollinearOverlap
                )
                    return true;
            }
        }

        return false;
    }

    private static GraphRect Bounds(GraphPoint a, GraphPoint b) =>
        new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));
}

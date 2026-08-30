namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("routing geometry: how far a routed edge keeps from a card and from another lane, in graph units")]
    private const float DefaultCorridorMargin = 6f;

    private float _corridorMargin = DefaultCorridorMargin;

    /// <summary>
    /// How far a routed edge keeps from a card and from the next lane, in graph units (6 by
    /// default). A corridor narrower than twice this holds no lane, so a canvas whose cards sit
    /// closer together than that — a dense layout — sets it from its own gaps, or every port is
    /// walled in and the plain path is drawn. Changing it drops the routes.
    /// </summary>
    public float CorridorMargin
    {
        get => _corridorMargin;
        set
        {
            if (!float.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), $"CorridorMargin must be finite, not {value}.");
            float margin = MathF.Max(0.5f, value);
            if (_corridorMargin == margin)
                return;
            _corridorMargin = margin;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    private bool _routeAroundObstacles;

    /// <summary>
    /// Route every step edge round the cards instead of through them. The route is computed from
    /// the live node rectangles on the first paint after any geometry change and cached until the
    /// next one; during a node drag or resize the moved node's edges take the plain path and the
    /// rest keep theirs. An edge with waypoints, a custom router, a non-step routing or a hidden
    /// endpoint, and a self-loop, are left alone. When both this and <see cref="SpreadStepEdges"/>
    /// are on, the router places the channels. Off by default.
    /// </summary>
    public bool RouteAroundObstacles
    {
        get => _routeAroundObstacles;
        set
        {
            if (_routeAroundObstacles == value)
                return;
            _routeAroundObstacles = value;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    private bool _bundleFanIn;

    /// <summary>
    /// With <see cref="RouteAroundObstacles"/>: edges arriving at one side of a node prefer the
    /// same conceptual corridor, then occupy distinct lanes immediately after any shared endpoint.
    /// Each edge keeps its own non-overlapping path for painting, hit-testing, and selection.
    /// </summary>
    public bool BundleFanIn
    {
        get => _bundleFanIn;
        set
        {
            if (_bundleFanIn == value)
                return;
            _bundleFanIn = value;
            InvalidateEdgeGeometry();
            Invalidate();
        }
    }

    /// <summary>The last router build's numbers; null until the router has run, and again after any change that drops the routes.</summary>
    public EdgeRoutingMetrics? LastRoutingMetrics { get; private set; }

    /// <summary>The last authoritative validation over every visible rendered edge; null after geometry changes.</summary>
    public GraphGeometryMetrics? LastGeometryMetrics { get; private set; }

    /// <summary>Validates every visible node and the exact cached paths that the graph renders.</summary>
    public GraphGeometryMetrics ValidateGeometry()
    {
        var metrics = GraphGeometryValidator.Validate(this);
        LastGeometryMetrics = metrics;
        return metrics;
    }

    internal int CorridorBuildCountForTests { get; private set; }

    internal EdgePath? PathForTests(string edgeId) => PathFor(Edges[edgeId]!);

    private Dictionary<string, EdgeRoute>? _corridorRoutes;

    private IReadOnlyList<GraphBridge> _corridorBridges = [];

    internal IReadOnlyList<GraphBridge> BridgesForValidation =>
        _corridorBridges.Concat(Edges.SelectMany(edge => edge.BridgeMarks)).ToList();

    /// <summary>Build the routes now rather than on the next paint, so <see cref="LastRoutingMetrics"/> can be read after a layout. Nothing happens with the router off.</summary>
    public void EnsureEdgesRouted()
    {
        if (!RouteAroundObstacles)
            return;
        if (_corridorRoutes is null)
            BuildCorridorRoutes();
    }

    private bool RouterEligible(GraphEdge edge) =>
        edge.Routing is GraphEdgeRouting.Straight or GraphEdgeRouting.Step or GraphEdgeRouting.SmoothStep or GraphEdgeRouting.Auto
        && edge.CustomRouter is null
        && edge.Waypoints.Count == 0
        && (!string.Equals(edge.SourceId, edge.TargetId, StringComparison.Ordinal) || edge.IsSelfLoopRoute)
        && EdgeEndpointsVisible(edge);

    /// <summary>A node drag or a resize is in flight.</summary>
    private bool GeometryGestureActive => _draggingNodes.Count > 0 || _resizeNode is not null;

    /// <summary>Whether the node, or an ancestor it rides on, is the one being dragged or resized.</summary>
    private bool MovingInGesture(string nodeId)
    {
        if (!GeometryGestureActive)
            return false;
        var node = Nodes[nodeId];
        int guard = 0;
        while (node is not null && guard++ < 64)
        {
            if (_draggingNodes.Contains(node) || ReferenceEquals(_resizeNode, node))
                return true;
            node = ParentOf(node);
        }

        return false;
    }

    /// <summary>The routed polyline for an edge, or null when the edge routes the plain way: router off, ineligible, moving in a gesture, or walled in.</summary>
    private EdgeRoute? CorridorRouteFor(GraphEdge edge)
    {
        if (!RouteAroundObstacles || !RouterEligible(edge))
            return null;
        if (MovingInGesture(edge.SourceId) || MovingInGesture(edge.TargetId))
            return null;
        if (_corridorRoutes is null)
            BuildCorridorRoutes();
        return _corridorRoutes!.GetValueOrDefault(edge.Id);
    }

    /// <summary>
    /// The sides an edge end may leave or enter by, with the point on each. A perimeter node
    /// offers all four. A fixed node offers every side that carries a handle of the right kind:
    /// the authored handle's own point on its side, the first such handle's point on any other,
    /// so a card with ports all round is routed by the cheapest side rather than the one the
    /// consumer named — among the sides that face the other card, since a side turned away
    /// only ever wraps the card. Insertion order is side order, so the router sees the same
    /// candidates in every process.
    /// </summary>
    private Dictionary<HandleSide, GraphPoint> CandidatePorts(GraphNode node, HandleKind kind, (GraphPoint Point, HandleSide Side) authored, GraphPoint toward)
    {
        var ports = new Dictionary<HandleSide, GraphPoint>();
        if (node.EdgeAttachment == EdgeAttachment.Perimeter)
        {
            foreach (var side in Enum.GetValues<HandleSide>())
                ports[side] = side == authored.Side ? authored.Point : PerimeterPoint(node, side);
            return ports;
        }

        ports[authored.Side] = authored.Point;
        var centre = NodeCentre(node);
        float dx = toward.X - centre.X;
        float dy = toward.Y - centre.Y;
        foreach (var side in Enum.GetValues<HandleSide>())
        {
            if (ports.ContainsKey(side))
                continue;
            bool faces = side switch
            {
                HandleSide.Left => dx < 0f,
                HandleSide.Right => dx > 0f,
                HandleSide.Top => dy < 0f,
                _ => dy > 0f,
            };
            if (!faces)
                continue;
            var handle = node.Handles.FirstOrDefault(h => h.Kind == kind && h.Side == side);
            if (handle is not null)
                ports[side] = HandlePosition(node, handle);
        }
        return ports;
    }

    private void BuildCorridorRoutes()
    {
        var clock = Stopwatch.StartNew();
        var obstacles = new List<GraphRect>(Nodes.Count);
        foreach (var node in Nodes)
        {
            if (!node.Visible)
                continue;
            obstacles.Add(node.ObstacleBounds);
        }

        var requests = new List<EdgeRouteRequest>(Edges.Count);
        foreach (var edge in Edges)
        {
            if (!RouterEligible(edge))
                continue;
            if (EndpointFor(edge, atEnd: false) is not { } source || EndpointFor(edge, atEnd: true) is not { } target)
                continue;
            var sourceNode = Nodes[edge.SourceId]!;
            var targetNode = Nodes[edge.TargetId]!;
            var sourcePorts = CandidatePorts(sourceNode, HandleKind.Source, source, NodeCentre(targetNode));
            var targetPorts = CandidatePorts(targetNode, HandleKind.Target, target, NodeCentre(sourceNode));
            var sourceSides = sourcePorts.Keys.ToArray();
            var targetSides = targetPorts.Keys.ToArray();
            var ports = new List<EdgePortCandidate>(sourceSides.Length * targetSides.Length);
            foreach (HandleSide sourceSide in sourceSides)
                foreach (HandleSide targetSide in targetSides)
                    ports.Add(new EdgePortCandidate(
                        sourceSide,
                        targetSide,
                        sourceSide == source.Side && targetSide == target.Side ? 0 : 1));

            requests.Add(new EdgeRouteRequest(
                edge.Id,
                edge.SourceId,
                edge.TargetId,
                sourceNode.ObstacleBounds,
                targetNode.ObstacleBounds,
                edge.Routing,
                ports,
                edge.IsResidualRoute,
                edge.SemanticRoutingPriority)
            {
                // A fixed point pins every candidate to it; only a card with one usable side
                // keeps that, so a card with handles on several sides lets the router pick.
                SourcePort = sourceNode.EdgeAttachment == EdgeAttachment.Fixed && sourceSides.Length == 1 ? source.Point : null,
                TargetPort = targetNode.EdgeAttachment == EdgeAttachment.Fixed && targetSides.Length == 1 ? target.Point : null,
                SourcePorts = sourcePorts,
                TargetPorts = targetPorts,
                ParallelEdgeIds = edge.ParallelRouteIds,
                IsSelfLoop = edge.IsSelfLoopRoute,
                IsPlanarAccepted = edge.IsPlanarAcceptedRoute,
                SourceRotationIndex = edge.SourceRotationIndex,
                SourceRotationCount = edge.SourceRotationCount,
                TargetRotationIndex = edge.TargetRotationIndex,
                TargetRotationCount = edge.TargetRotationCount,
            });
        }

        requests = ApplyCyclicPorts(requests);
        var result = UnifiedEdgeRouter.Compute(requests, obstacles, CorridorMargin, BundleFanIn);
        var routes = new Dictionary<string, EdgeRoute>(result.Routes.Count);
        foreach (var route in result.Routes)
            routes[route.EdgeId] = route;
        _corridorRoutes = routes;
        _corridorBridges = GraphGeometryValidator.BuildRenderedBridges(this, CorridorMargin);
        var routedIds = routes.Keys.ToHashSet(StringComparer.Ordinal);
        var occluded = requests
            .Where(request => !routedIds.Contains(request.EdgeId))
            .Select(request => request.EdgeId)
            .Order(StringComparer.Ordinal)
            .ToList();
        LastRoutingMetrics = new EdgeRoutingMetrics(
            requests.Count,
            result.Routes.Count(route => route.Searched),
            occluded.Count,
            result.Routes.Sum(route => route.Crossings) / 2,
            result.Routes.Sum(route => route.Bends),
            clock.ElapsedMilliseconds)
        {
            OccludedEdges = occluded,
            WalledIn = result.WalledIn,
            ConflictCandidates = result.Diagnostics.ConflictCandidates,
            BridgeCandidates = result.Diagnostics.BridgeCandidates,
        };
        CorridorBuildCountForTests++;
    }

    private List<EdgeRouteRequest> ApplyCyclicPorts(List<EdgeRouteRequest> requests)
    {
        var accepted = requests
            .Where(request => request.IsPlanarAccepted && !request.IsResidual && !request.IsSelfLoop)
            .OrderBy(request => request.EdgeId, StringComparer.Ordinal)
            .ToArray();
        if (accepted.Length == 0)
            return requests;

        var adjacent = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var requestIndicesAtNode = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int requestIndex = 0; requestIndex < accepted.Length; requestIndex++)
        {
            EdgeRouteRequest request = accepted[requestIndex];
            AddNeighbor(request.SourceNodeId, request.TargetNodeId);
            AddNeighbor(request.TargetNodeId, request.SourceNodeId);
            AddRequest(request.SourceNodeId, requestIndex);
            AddRequest(request.TargetNodeId, requestIndex);
        }

        var choice = new Dictionary<(string EdgeId, bool AtTarget), (GraphPoint Point, HandleSide Side)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in adjacent.Keys.Order(StringComparer.Ordinal))
        {
            if (!seen.Add(root))
                continue;
            var componentNodes = new SortedSet<string>(StringComparer.Ordinal) { root };
            var componentRequestIndices = new SortedSet<int>();
            var pending = new Queue<string>();
            pending.Enqueue(root);
            while (pending.Count > 0)
            {
                string node = pending.Dequeue();
                foreach (int requestIndex in requestIndicesAtNode[node])
                    componentRequestIndices.Add(requestIndex);
                foreach (string neighbor in adjacent[node])
                {
                    componentNodes.Add(neighbor);
                    if (seen.Add(neighbor))
                        pending.Enqueue(neighbor);
                }
            }

            EdgeRouteRequest[] component = componentRequestIndices
                .Select(requestIndex => accepted[requestIndex])
                .ToArray();
            var incidencesByNode = componentNodes.ToDictionary(
                nodeId => nodeId,
                _ => new List<CyclicIncidence>(),
                StringComparer.Ordinal);
            foreach (EdgeRouteRequest request in component)
            {
                incidencesByNode[request.SourceNodeId].AddRange(IncidencesAt(request, request.SourceNodeId));
                incidencesByNode[request.TargetNodeId].AddRange(IncidencesAt(request, request.TargetNodeId));
            }
            CyclicOrientation positive = Evaluate(incidencesByNode, orientation: 1);
            CyclicOrientation negative = Evaluate(incidencesByNode, orientation: -1);
            CyclicOrientation? selected = positive.Valid && negative.Valid
                ? (positive.Score <= negative.Score ? positive : negative)
                : positive.Valid
                    ? positive
                    : negative.Valid
                        ? negative
                        : null;
            if (selected is null)
                continue;
            foreach (EdgeRouteRequest request in component)
            {
                AddChoice(request, atTarget: false, selected);
                AddChoice(request, atTarget: true, selected);
            }
        }

        return requests.Select(request =>
        {
            bool hasSource = choice.TryGetValue((request.EdgeId, false), out var source);
            bool hasTarget = choice.TryGetValue((request.EdgeId, true), out var target);
            if (!hasSource && !hasTarget)
                return request;
            EdgePortCandidate[] ports = request.Ports
                .Where(port => (!hasSource || port.Source == source.Side)
                    && (!hasTarget || port.Target == target.Side))
                .ToArray();
            if (ports.Length == 0)
                return request;
            return request with
            {
                Ports = ports,
                SourcePort = hasSource ? source.Point : request.SourcePort,
                TargetPort = hasTarget ? target.Point : request.TargetPort,
                SourcePortIsCyclic = hasSource,
                TargetPortIsCyclic = hasTarget,
            };
        }).ToList();

        void AddNeighbor(string node, string neighbor)
        {
            if (!adjacent.TryGetValue(node, out var neighbors))
                adjacent[node] = neighbors = new SortedSet<string>(StringComparer.Ordinal);
            neighbors.Add(neighbor);
        }

        void AddRequest(string node, int requestIndex)
        {
            if (!requestIndicesAtNode.TryGetValue(node, out List<int>? indices))
                requestIndicesAtNode[node] = indices = [];
            indices.Add(requestIndex);
        }

        CyclicOrientation Evaluate(
            IReadOnlyDictionary<string, List<CyclicIncidence>> incidencesByNode,
            int orientation)
        {
            var phases = new Dictionary<string, float>(StringComparer.Ordinal);
            double total = 0d;
            foreach (string nodeId in incidencesByNode.Keys.Order(StringComparer.Ordinal))
            {
                GraphNode? node = Nodes[nodeId];
                if (node is null || node.EdgeAttachment != EdgeAttachment.Perimeter)
                    continue;
                CyclicIncidence[] incidences = incidencesByNode[nodeId]
                    .GroupBy(incidence => (incidence.Index, incidence.Count))
                    .Select(group => group.OrderBy(value => value.EdgeId, StringComparer.Ordinal).First())
                    .OrderBy(incidence => incidence.EdgeId, StringComparer.Ordinal)
                    .ToArray();
                if (incidences.Length == 0
                    || incidences.Select(incidence => incidence.Count).Distinct().Count() != 1)
                    continue;
                if (!CyclicOrderMatches(incidences, orientation))
                    return new CyclicOrientation(orientation, double.PositiveInfinity, phases, Valid: false);

                float bestPhase = 0f;
                double bestScore = double.PositiveInfinity;
                string bestEdge = "";
                var candidates = incidences
                    .Select(incidence => (
                        Phase: NormalizeAngle(incidence.Bearing
                            - (orientation * MathF.Tau * incidence.Index / incidence.Count)),
                        incidence.EdgeId))
                    .OrderBy(candidate => candidate.Phase)
                    .ThenBy(candidate => candidate.EdgeId, StringComparer.Ordinal)
                    .ToArray();
                int count = candidates.Length;
                var wrapped = new double[count * 3];
                for (int index = 0; index < count; index++)
                {
                    double phase = candidates[index].Phase;
                    wrapped[index] = phase - Math.Tau;
                    wrapped[index + count] = phase;
                    wrapped[index + (count * 2)] = phase + Math.Tau;
                }
                var sum = new double[wrapped.Length + 1];
                var squared = new double[wrapped.Length + 1];
                for (int index = 0; index < wrapped.Length; index++)
                {
                    sum[index + 1] = sum[index] + wrapped[index];
                    squared[index + 1] = squared[index] + (wrapped[index] * wrapped[index]);
                }
                int lower = 0;
                foreach (var candidate in candidates)
                {
                    double phase = candidate.Phase;
                    double threshold = phase - Math.PI;
                    while (lower < wrapped.Length && wrapped[lower] < threshold)
                        lower++;
                    int upper = lower + count;
                    double windowSum = sum[upper] - sum[lower];
                    double windowSquared = squared[upper] - squared[lower];
                    double score = Math.Max(
                        0d,
                        windowSquared - (2d * phase * windowSum) + (count * phase * phase));
                    if (score < bestScore
                        || (score == bestScore && phase < bestPhase)
                        || (score == bestScore && phase == bestPhase
                            && StringComparer.Ordinal.Compare(candidate.EdgeId, bestEdge) < 0))
                    {
                        bestScore = score;
                        bestPhase = candidate.Phase;
                        bestEdge = candidate.EdgeId;
                    }
                }
                phases[nodeId] = bestPhase;
                total += bestScore;
            }
            return new CyclicOrientation(orientation, total, phases, Valid: true);
        }

        IEnumerable<CyclicIncidence> IncidencesAt(EdgeRouteRequest request, string nodeId)
        {
            bool source = string.Equals(request.SourceNodeId, nodeId, StringComparison.Ordinal);
            bool target = string.Equals(request.TargetNodeId, nodeId, StringComparison.Ordinal);
            if (!source && !target)
                yield break;
            int index = source ? request.SourceRotationIndex : request.TargetRotationIndex;
            int count = source ? request.SourceRotationCount : request.TargetRotationCount;
            GraphPoint? fixedPort = source ? request.SourcePort : request.TargetPort;
            if (fixedPort is not null || count <= 0 || index < 0 || index >= count)
                yield break;
            string otherId = source ? request.TargetNodeId : request.SourceNodeId;
            GraphNode? node = Nodes[nodeId];
            GraphNode? other = Nodes[otherId];
            if (node is null || other is null)
                yield break;
            GraphPoint centre = NodeCentre(node);
            GraphPoint otherCentre = NodeCentre(other);
            yield return new CyclicIncidence(
                request.EdgeId,
                otherId,
                index,
                count,
                MathF.Atan2(otherCentre.Y - centre.Y, otherCentre.X - centre.X));
        }

        void AddChoice(EdgeRouteRequest request, bool atTarget, CyclicOrientation orientation)
        {
            string nodeId = atTarget ? request.TargetNodeId : request.SourceNodeId;
            GraphNode? node = Nodes[nodeId];
            if (node is null
                || node.EdgeAttachment != EdgeAttachment.Perimeter
                || !orientation.Phases.ContainsKey(nodeId))
                return;
            int index = atTarget ? request.TargetRotationIndex : request.SourceRotationIndex;
            int count = atTarget ? request.TargetRotationCount : request.SourceRotationCount;
            GraphPoint? authored = atTarget ? request.TargetPort : request.SourcePort;
            if (authored is not null || count <= 0 || index < 0 || index >= count)
                return;

            GraphPoint centre = NodeCentre(node);
            float angle = orientation.Phases[nodeId]
                + (orientation.Sign * MathF.Tau * index / count);
            float width = node.EffectiveWidth;
            float height = node.EffectiveHeight;
            var toward = new GraphPoint(
                (width / 2f) + (MathF.Cos(angle) * 1000f),
                (height / 2f) + (MathF.Sin(angle) * 1000f));
            GraphPoint local = ShapeGeometryRegistry.For(node.Shape ?? GraphShape.Rectangle)
                .PerimeterToward(width, height, toward);
            var point = new GraphPoint(node.X + local.X, node.Y + local.Y);
            choice[(request.EdgeId, atTarget)] = (
                point,
                SideFromNormal(point.X - centre.X, point.Y - centre.Y));
        }

        static float NormalizeAngle(float angle)
        {
            float normalized = angle % MathF.Tau;
            return normalized < 0f ? normalized + MathF.Tau : normalized;
        }

        static bool CyclicOrderMatches(IReadOnlyList<CyclicIncidence> incidences, int orientation)
        {
            CyclicIncidence[] sectors = incidences
                .GroupBy(incidence => incidence.OtherId, StringComparer.Ordinal)
                .Select(group => group
                    .OrderBy(incidence => incidence.Index)
                    .ThenBy(incidence => incidence.EdgeId, StringComparer.Ordinal)
                    .First())
                .ToArray();
            if (sectors.Length < 2)
                return true;
            int[] actual = sectors
                .OrderBy(incidence => NormalizeAngle(incidence.Bearing))
                .ThenBy(incidence => incidence.OtherId, StringComparer.Ordinal)
                .ThenBy(incidence => incidence.EdgeId, StringComparer.Ordinal)
                .Select(incidence => incidence.Index)
                .ToArray();
            int[] expected = sectors.OrderBy(incidence => incidence.Index)
                .Select(incidence => incidence.Index)
                .ToArray();
            if (orientation < 0)
                Array.Reverse(expected);
            return CircularSequenceMatches(actual, expected);
        }

        static bool CircularSequenceMatches(IReadOnlyList<int> actual, IReadOnlyList<int> expected)
        {
            if (actual.Count != expected.Count)
                return false;
            if (actual.Count == 0)
                return true;

            var prefix = new int[expected.Count];
            for (int index = 1, matched = 0; index < expected.Count; index++)
            {
                while (matched > 0 && expected[index] != expected[matched])
                    matched = prefix[matched - 1];
                if (expected[index] == expected[matched])
                    matched++;
                prefix[index] = matched;
            }

            int found = 0;
            for (int index = 0; index < (actual.Count * 2) - 1; index++)
            {
                int value = actual[index % actual.Count];
                while (found > 0 && value != expected[found])
                    found = prefix[found - 1];
                if (value == expected[found])
                    found++;
                if (found == expected.Count)
                    return true;
            }
            return false;
        }
    }

    private readonly record struct CyclicIncidence(
        string EdgeId,
        string OtherId,
        int Index,
        int Count,
        float Bearing);

    private sealed record CyclicOrientation(
        int Sign,
        double Score,
        IReadOnlyDictionary<string, float> Phases,
        bool Valid);

    /// <summary>
    /// A node's geometry changed. With the router on and no gesture in flight that is a whole
    /// rebuild — the lanes of edges that did not move change too; during a gesture only the node's
    /// own edges are evicted, and they route the plain way until the drop rebuilds everything.
    /// </summary>
    private void InvalidateEdgeGeometryAround(GraphNode node)
    {
        if (RouteAroundObstacles && !GeometryGestureActive)
        {
            InvalidateEdgeGeometry();
            return;
        }

        InvalidateEdgeGeometryFor(node);
    }
}

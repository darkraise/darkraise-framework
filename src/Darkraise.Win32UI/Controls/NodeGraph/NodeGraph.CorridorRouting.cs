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
            var sourceSides = sourceNode.EdgeAttachment == EdgeAttachment.Perimeter
                ? Enum.GetValues<HandleSide>()
                : [source.Side];
            var targetSides = targetNode.EdgeAttachment == EdgeAttachment.Perimeter
                ? Enum.GetValues<HandleSide>()
                : [target.Side];
            var sourcePorts = sourceNode.EdgeAttachment == EdgeAttachment.Perimeter
                ? sourceSides.ToDictionary(
                    side => side,
                    side => side == source.Side ? source.Point : PerimeterPoint(sourceNode, side))
                : null;
            var targetPorts = targetNode.EdgeAttachment == EdgeAttachment.Perimeter
                ? targetSides.ToDictionary(
                    side => side,
                    side => side == target.Side ? target.Point : PerimeterPoint(targetNode, side))
                : null;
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
                SourcePort = sourceNode.EdgeAttachment == EdgeAttachment.Fixed ? source.Point : null,
                TargetPort = targetNode.EdgeAttachment == EdgeAttachment.Fixed ? target.Point : null,
                SourcePorts = sourcePorts,
                TargetPorts = targetPorts,
                ParallelEdgeIds = edge.ParallelRouteIds,
                IsSelfLoop = edge.IsSelfLoopRoute,
                IsPlanarAccepted = edge.IsPlanarAcceptedRoute,
            });
        }

        var result = UnifiedEdgeRouter.Compute(requests, obstacles, CorridorMargin, BundleFanIn);
        var routes = new Dictionary<string, EdgeRoute>(result.Routes.Count);
        foreach (var route in result.Routes)
            routes[route.EdgeId] = route;
        _corridorRoutes = routes;
        _corridorBridges = result.Bridges;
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

namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide edge defaults and routing behaviour.</summary>
public sealed class GraphEdgeOptions : GraphOptionsGroup
{
    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;
    private bool _spreadStepEdges;
    private bool _routeAroundObstacles;
    private bool _bundleFanIn;
    private float _corridorMargin = 6f; // clearance in graph units the corridor router keeps around each card

    /// <summary>The path shape an edge is drawn with; see <see cref="GraphEdgeRouting"/>.</summary>
    public GraphEdgeRouting Routing
    {
        get => _routing;
        set => Set(ref _routing, value);
    }

    /// <summary>
    /// Give every step-routed edge that turns in the same gap its own channel across that gap,
    /// instead of all of them turning on the midpoint and drawing one line over another. Edges are
    /// grouped by the node side they arrive at; within a group the channels run in source order so
    /// the crossing runs do not cross each other. Off by default: a hand-placed diagram expects the
    /// midpoint. Edges with waypoints, a custom router, or a non-step routing are left alone.
    /// </summary>
    public bool SpreadStepEdges
    {
        get => _spreadStepEdges;
        set => Set(ref _spreadStepEdges, value);
    }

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
        set => Set(ref _routeAroundObstacles, value);
    }

    /// <summary>
    /// With <see cref="RouteAroundObstacles"/>: edges arriving at one side of a node prefer the
    /// same conceptual corridor, then occupy distinct lanes immediately after any shared endpoint.
    /// Each edge keeps its own non-overlapping path for painting, hit-testing, and selection.
    /// </summary>
    public bool BundleFanIn
    {
        get => _bundleFanIn;
        set => Set(ref _bundleFanIn, value);
    }

    /// <summary>
    /// How far a routed edge keeps from a card and from the next lane, in graph units (6 by
    /// default). A corridor narrower than twice this holds no lane, so a canvas whose cards sit
    /// closer together than that — a dense layout — sets it from its own gaps, or every port is
    /// walled in and the plain path is drawn. Changing it drops the routes.
    /// <para/>
    /// Note the stored value can differ from the assigned one: the half-unit floor is part of the
    /// contract, not a guard around it.
    /// </summary>
    public float CorridorMargin
    {
        get => _corridorMargin;
        set
        {
            if (!float.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), $"CorridorMargin must be finite, not {value}.");
            Set(ref _corridorMargin, MathF.Max(0.5f, value));
        }
    }
}

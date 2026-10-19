namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide edge defaults and routing behaviour.</summary>
public sealed class GraphEdgeOptions : GraphOptionsGroup
{
    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;
    private bool _spreadStepEdges;
    private bool _routeAroundObstacles;
    private bool _bundleFanIn;
    private bool _showBridges = true;
    private float _corridorMargin = 6f; // clearance in graph units the corridor router keeps around each card
    private float _minStrokeDevicePixels = 1f; // the thinnest an edge line is painted, in device pixels
    private float _reconnectGripOffset;
    private float _reconnectGripRadius;

    /// <summary>The path shape an edge is drawn with; see <see cref="GraphEdgeRouting"/>.</summary>
    public GraphEdgeRouting Routing
    {
        get => _routing;
        set => Set(ref _routing, value);
    }

    /// <summary>
    /// Screen pixels. Zero (the default) keeps the reconnect grip on the edge's end, where it sits on the node. A positive
    /// value sets each end's grip back that far along the drawn path, clamped to a third of the path, so a small node
    /// keeps its own body for dragging; such grips are painted while the edge is selected. A modified press does not
    /// reconnect; it acts as the same press off the grip would. Set <see cref="ReconnectGripRadius"/> first: a grip with
    /// no radius can never be hit.
    /// </summary>
    public float ReconnectGripOffset
    {
        get => _reconnectGripOffset;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(ReconnectGripOffset),
                    value,
                    "A reconnect grip offset must be finite and not negative."
                );
            if (value > 0f && _reconnectGripRadius <= 0f)
                throw new InvalidOperationException(
                    "Set ReconnectGripRadius before a positive ReconnectGripOffset: a grip with no radius can never be hit."
                );
            Set(ref _reconnectGripOffset, value);
        }
    }

    /// <summary>Screen pixels: the press radius of a set-back reconnect grip (see <see cref="ReconnectGripOffset"/>).</summary>
    public float ReconnectGripRadius
    {
        get => _reconnectGripRadius;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(ReconnectGripRadius),
                    value,
                    "A reconnect grip radius must be finite and not negative."
                );
            if (value <= 0f && _reconnectGripOffset > 0f)
                throw new InvalidOperationException("A positive ReconnectGripOffset needs a positive ReconnectGripRadius.");
            Set(ref _reconnectGripRadius, value);
        }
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
    /// Whether a crossing is drawn as a jump: a gap knocked out of the under-edge and an arc on the
    /// over-edge. On by default, which is right for a diagram of a few dozen edges. Turn it off for a
    /// dense graph, where the arcs outnumber the nodes and each one reads as a third object at the
    /// crossing; the edges then simply cross.
    /// <para>
    /// Paint only. The bridge MARKS are still computed and still reported by
    /// <c>ValidateGeometry</c>, so a consumer measuring how many crossings are marked sees the same
    /// numbers either way.
    /// </para>
    /// </summary>
    public bool ShowBridges
    {
        get => _showBridges;
        set => Set(ref _showBridges, value);
    }

    /// <summary>
    /// The thinnest an edge line is painted, in device pixels (1 by default) — covering both the
    /// main stroke and a bridge jump arc over it, which is the same line at a crossing. A one-unit
    /// stroke zoomed out to a quarter would cover a quarter of a pixel and drop out of the raster;
    /// with the floor it stays a pixel wide until zooming in thickens it past that. Paint-time
    /// only: markers, hit-testing and the retained stroke geometry keep the edge's graph-unit
    /// width. 0 turns the floor off.
    /// </summary>
    public float MinStrokeDevicePixels
    {
        get => _minStrokeDevicePixels;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    $"MinStrokeDevicePixels must be zero or positive, not {value}."
                );
            Set(ref _minStrokeDevicePixels, value);
        }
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

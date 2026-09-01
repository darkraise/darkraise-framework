namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide edge defaults and routing behaviour.</summary>
public sealed class GraphEdgeOptions : GraphOptionsGroup
{
    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;
    private bool _spreadStepEdges;
    private bool _routeAroundObstacles;
    private bool _bundleFanIn;
    private float _corridorMargin = 6f; // clearance in graph units the corridor router keeps around each card

    /// <summary>Backs the control's <c>ConnectionLineRouting</c>, renamed.</summary>
    public GraphEdgeRouting Routing
    {
        get => _routing;
        set => Set(ref _routing, value);
    }

    public bool SpreadStepEdges
    {
        get => _spreadStepEdges;
        set => Set(ref _spreadStepEdges, value);
    }

    public bool RouteAroundObstacles
    {
        get => _routeAroundObstacles;
        set => Set(ref _routeAroundObstacles, value);
    }

    public bool BundleFanIn
    {
        get => _bundleFanIn;
        set => Set(ref _bundleFanIn, value);
    }

    /// <summary>
    /// Validation and the half-unit floor live here, not on the control's forwarder, so a direct
    /// group write is held to the same contract. Note the stored value can differ from the
    /// assigned one: the clamp is part of the contract, not a guard around it.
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

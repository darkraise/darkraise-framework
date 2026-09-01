namespace Darkraise.Win32UI.Controls;

/// <summary>Built-in edge path shapes, ported from xyflow.</summary>
public enum GraphEdgeRouting
{
    Bezier,
    SimpleBezier,
    Straight,
    Step,
    SmoothStep,

    /// <summary>Chooses an exact visible straight segment first, then an obstacle-avoiding polyline.</summary>
    Auto,
}

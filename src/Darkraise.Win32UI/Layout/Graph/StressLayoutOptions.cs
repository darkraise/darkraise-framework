namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>How a hub's children are laid out in the seed: a vertical band reading east, a full
/// circle, or East for a hub with a forest parent and Full for a root.</summary>
public enum Wedge
{
    Auto,
    East,
    Full,
}

/// <summary>Options of <see cref="StressLayout"/>. See the 2026-08-30 stress layout design, §7.</summary>
public sealed record StressLayoutOptions
{
    /// <summary>Gap between footprints after inflation, in graph units.</summary>
    public float NodeSpacing { get; init; } = 16f;

    /// <summary>Width over height of a component's point cloud.</summary>
    public float TargetAspect { get; init; } = 1.25f;

    /// <summary>How many graph hops a stress target may span.</summary>
    public int Hops { get; init; } = 3;

    /// <summary>How many pivots hold the global shape.</summary>
    public int Pivots { get; init; } = 32;

    public int MaxIterations { get; init; } = 300;

    /// <summary>Read only by the metric counter; the layout itself is style-agnostic.</summary>
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    /// <summary>Per anchor id; null means <see cref="Wedge.Auto"/> everywhere.</summary>
    public Func<string, Wedge>? WedgeOf { get; init; }
}

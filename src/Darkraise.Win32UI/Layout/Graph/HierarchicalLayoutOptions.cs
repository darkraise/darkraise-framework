namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="HierarchicalLayout"/>. <see cref="EdgeSpacing"/> is the
/// width of one edge channel: the gap before a column that two or more edges enter grows to
/// <c>(arriving + 1) × EdgeSpacing</c> so a renderer that spreads step edges can give each its own
/// vertical run; 0 keeps every gap at <see cref="LayerSpacing"/>. <see cref="Compact"/> turns on
/// the balance pass that moves nodes down within their slack toward their neighbours.
/// </summary>
public sealed record HierarchicalLayoutOptions
{
    public LayoutOrientation Orientation { get; init; } = LayoutOrientation.LeftToRight;

    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public float EdgeThickness { get; init; } = 2f;

    public bool Compact { get; init; } = true;

    public int Sweeps { get; init; } = 8;

    /// <summary>Channel-aware gaps for orthogonal edges; the straight-line occlusion pass otherwise.</summary>
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
}

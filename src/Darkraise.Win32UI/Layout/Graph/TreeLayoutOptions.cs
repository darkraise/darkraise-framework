namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>How a subtree is arranged beside its parent.</summary>
public enum TreePlacer
{
    /// <summary>Every depth is a column; sibling subtrees pack by contour.</summary>
    Layered,

    /// <summary>Up to three children stack in one column; four or more fill a near-square grid.</summary>
    Compact,
}

/// <summary>Where a parent sits against its children on the cross axis.</summary>
public enum ParentAlignment
{
    Centre,
    Leading,
}

public sealed record TreeLayoutOptions
{
    public LayoutOrientation Orientation { get; init; } = LayoutOrientation.LeftToRight;

    public TreePlacer Placer { get; init; } = TreePlacer.Layered;

    public ParentAlignment ParentAlignment { get; init; } = ParentAlignment.Centre;

    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    /// <summary>Width of one edge channel; with <see cref="LayoutEdgeStyle.Orthogonal"/> the gap before a depth that two or more edges enter grows to <c>(arriving + 1) × EdgeSpacing</c>.</summary>
    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
}

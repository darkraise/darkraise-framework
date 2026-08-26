namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. A core deeper than <see cref="FoldDepth"/>
/// goes through the force simulation, which folds a chain every <see cref="FoldColumns"/> cards;
/// a shallower one is drawn as a cascade, where a node's children wrap into rows of
/// <see cref="ChildrenPerRow"/>. <see cref="FanOf"/> says per node id how a hub fans its
/// spokes; null fans a hub all round when its spokes all lead the same way (a star) and east when
/// they sit on both sides of the flow (the middle of a chain). Spokes of an east-fanning hub are
/// not spokes at all — they cascade with the rest, the way a flow's leaves read.
/// </summary>
public sealed record OrganicLayoutOptions
{
    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    public int FoldColumns { get; init; } = 8;

    public int FoldDepth { get; init; } = 16;

    public int TightenRounds { get; init; } = 6;

    /// <summary>How many children the cascade puts in one row before it wraps; values below 1 read as 1, which stacks them.</summary>
    public int ChildrenPerRow { get; init; } = 4;

    public Func<string, FanSpan>? FanOf { get; init; }
}

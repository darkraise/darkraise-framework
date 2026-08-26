namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. A core deeper than <see cref="FoldDepth"/>
/// goes through the force simulation, which folds a chain every <see cref="FoldColumns"/> cards;
/// a shallower one is drawn as a cascade whose rows fold toward <see cref="AspectRatio"/>.
/// <see cref="FanOf"/> says per node id how a hub fans its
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

    /// <summary>A chain of more than this many cards wraps under its own first card; values below 2 read as 2.</summary>
    public int FoldColumns { get; init; } = 8;

    public int FoldDepth { get; init; } = 16;

    public int TightenRounds { get; init; } = 6;

    /// <summary>The least gap before a column, whatever <see cref="LayerSpacing"/> says — one router corridor, two margins and a lane, so a link can pass between columns.</summary>
    public float MinimumGap { get; init; } = 32f;

    /// <summary>Width over height the cascade folds each block toward; values at or below 0 read as 1.6.</summary>
    public float AspectRatio { get; init; } = 1.6f;

    public Func<string, FanSpan>? FanOf { get; init; }
}

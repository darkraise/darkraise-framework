namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Spacing and behaviour of <see cref="OrganicLayout"/>. An island is cut into rigid bodies —
/// fans, rings, each source's private tree — and a tree body is drawn as a cascade: columns by
/// depth, siblings stacked, a chain longer than <see cref="FoldColumns"/> wrapping under itself;
/// several bodies are placed by the force simulation. The gap before a column is never narrower
/// than <see cref="MinimumGap"/>, so the router has a corridor between columns.
/// <see cref="HintOf"/> supplies generic body hints. <see cref="FanOf"/> remains the compatible
/// fan-only form when <see cref="HintOf"/> is null. A null fan maps a hub all round when
/// its spokes all lead the same way (a star) and east when they sit on both sides of the flow
/// (the middle of a chain). Spokes of an east-fanning hub are not spokes at all — they cascade
/// with the rest, the way a flow's leaves read. <see cref="PackingHintOf"/> supplies reference
/// preferences for whole islands and <see cref="TargetAspect"/> is independent of any viewport.
/// <see cref="AspectRatio"/> is retained for source compatibility and is not used by Organic.
/// </summary>
public sealed record OrganicLayoutOptions
{
    public float LayerSpacing { get; init; } = 40f;

    public float NodeSpacing { get; init; } = 16f;

    public float EdgeSpacing { get; init; } = 8f;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;

    /// <summary>A chain of more than this many cards wraps under its own first card; values below 2 read as 2.</summary>
    public int FoldColumns { get; init; } = 8;

    public int TightenRounds { get; init; } = 6;

    /// <summary>The least gap before a column, whatever <see cref="LayerSpacing"/> says — one router corridor, two margins and a lane, so a link can pass between columns.</summary>
    public float MinimumGap { get; init; } = 32f;

    /// <summary>Legacy consumer value retained for source compatibility; Organic does not read it.</summary>
    public float AspectRatio { get; init; } = 1.6f;

    /// <summary>Width over height of the stable Organic drawing sheet.</summary>
    public float TargetAspect { get; init; } = 1.25f;

    /// <summary>Generic per-anchor structural hint. It takes precedence over <see cref="FanOf"/>.</summary>
    public Func<string, OrganicLayoutHint>? HintOf { get; init; }

    /// <summary>Reference-oriented packing preference aggregated over each link-connected island.</summary>
    public Func<string, OrganicIslandPackingHint>? PackingHintOf { get; init; }

    /// <summary>Compatible fan-only hint used when <see cref="HintOf"/> is null.</summary>
    public Func<string, FanSpan>? FanOf { get; init; }
}

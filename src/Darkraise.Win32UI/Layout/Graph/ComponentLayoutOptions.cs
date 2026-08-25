namespace Darkraise.Win32UI.Layout.Graph;

/// <summary>Where nodes with no edges and no constraints go: flowing in rows above the bands, or
/// packed as one-node bands like everything else.</summary>
public enum IsolatedNodePlacement
{
    FlowFirst,
    Separate,
}

/// <summary>
/// Packing of <see cref="ComponentLayout"/>. <see cref="ShelfWidth"/> 0 derives the shelf from
/// the bands' total area and <see cref="AspectRatio"/> (width over height); a band may overhang a
/// shelf by half its width before wrapping, so a small change cannot flip the packing into a
/// column.
/// </summary>
public sealed record ComponentLayoutOptions
{
    public float ShelfWidth { get; init; }

    public float AspectRatio { get; init; } = 1.6f;

    public float BandGapX { get; init; } = 32f;

    public float BandGapY { get; init; } = 32f;

    public float FlowGapX { get; init; } = 16f;

    public float FlowGapY { get; init; } = 8f;

    public IsolatedNodePlacement IsolatedNodes { get; init; } = IsolatedNodePlacement.FlowFirst;
}

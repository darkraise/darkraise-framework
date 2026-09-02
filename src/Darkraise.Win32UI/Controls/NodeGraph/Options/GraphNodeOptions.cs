namespace Darkraise.Win32UI.Controls;

/// <summary>Graph-wide node defaults. Each has a nullable per-node override that inherits from here.</summary>
public sealed class GraphNodeOptions : GraphOptionsGroup
{
    private GraphHandleVisibility _handleVisibility;

    private NodeChrome _chrome;

    private LabelPlacement _labelPlacement;

    private bool _labelInFootprint;

    /// <summary>When node handles are painted; see <see cref="GraphHandleVisibility"/>.</summary>
    public GraphHandleVisibility HandleVisibility
    {
        get => _handleVisibility;
        set => Set(ref _handleVisibility, value);
    }

    /// <summary>Whether a node carries a card by default; see <see cref="NodeChrome"/>.</summary>
    public NodeChrome Chrome
    {
        get => _chrome;
        set => Set(ref _chrome, value);
    }

    /// <summary>Where a node's name is drawn relative to its box.</summary>
    public LabelPlacement LabelPlacement
    {
        get => _labelPlacement;
        set => Set(ref _labelPlacement, value);
    }

    /// <summary>
    /// Whether an outside caption is part of the footprint that layout and routing see, rather than
    /// paint alone. Off by default: the tightest packing is the one that ignores a caption, and a
    /// consumer that wants the space reserved is doing so deliberately.
    /// </summary>
    public bool LabelInFootprint
    {
        get => _labelInFootprint;
        set => Set(ref _labelInFootprint, value);
    }
}

namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>Graph-wide node defaults. Each has a nullable per-node override that inherits from here.</summary>
public sealed class GraphNodeOptions : GraphOptionsGroup
{
    private GraphHandleVisibility _handleVisibility;

    private NodeChrome _chrome;

    private float? _padding;

    private GraphSize _minSize;

    private LabelPlacement _labelPlacement;

    private bool _labelInFootprint;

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

    /// <summary>
    /// Space between a node's box and its content, in graph units. Null does not mean zero: it means
    /// "whatever the chrome implies", which is the theme's container padding for a box and nothing
    /// for a node without one. Left null a theme change moves the padding with it, which is why it
    /// is not simply defaulted to a number here.
    /// <para/>
    /// Applies only to the built-in card templates. A consumer-registered template
    /// (<see cref="NodeGraph.RegisterNodeType"/>) resolves this graph-wide value to zero, because its
    /// content is laid out to fill the box it is given and an inset it never asked for would squeeze
    /// it. The per-node <see cref="GraphNode.Padding"/> override does reach one: writing it on a
    /// single node is that consumer asking for the inset rather than inheriting it by accident.
    /// </summary>
    public float? Padding
    {
        get => _padding;
        set
        {
            RequirePadding(value, nameof(Padding));
            Set(ref _padding, value);
        }
    }

    /// <summary>
    /// A floor on the MEASURED footprint, in graph units — distinct from <see cref="GraphNode.MinWidth"/>
    /// and <see cref="GraphNode.MinHeight"/>, which bound the resize gesture and are unaffected by this.
    /// Zero by default so a graph that sets nothing gets exactly what its content measures.
    /// </summary>
    public GraphSize MinSize
    {
        get => _minSize;
        set
        {
            RequireMinSize(value, nameof(MinSize));
            Set(ref _minSize, value);
        }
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

    /// <summary>
    /// Shared with the per-node override so a value is held to the same contract wherever it is
    /// written. A negative padding is not a smaller inset, it is content pushed outside its own box.
    /// </summary>
    internal static void RequirePadding(float? value, [CallerMemberName] string? name = null)
    {
        if (value is { } padding && (!float.IsFinite(padding) || padding < 0f))
            throw new ArgumentOutOfRangeException(name, padding, "Node padding must be finite and non-negative.");
    }

    /// <summary>Shared with the per-node override; see <see cref="RequirePadding"/>.</summary>
    internal static void RequireMinSize(GraphSize? value, [CallerMemberName] string? name = null)
    {
        if (value is not { } size)
            return;

        if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width < 0f || size.Height < 0f)
            throw new ArgumentOutOfRangeException(name, size, "A node minimum size must be finite and non-negative.");
    }
}

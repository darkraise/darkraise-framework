namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Theming;

/// <summary>How the pointer behaves on the canvas.</summary>
public sealed class GraphInteractionOptions : GraphOptionsGroup
{
    private bool _autoPan = true;
    private bool _alignmentGuides = true;
    private CanvasDragMode _canvasDragMode = CanvasDragMode.Marquee;
    private bool _interactive = true;
    private Func<GraphConnection, bool>? _isValidConnection;
    private Func<GraphContextEventArgs, ContextMenu?>? _canvasContextMenu;
    private GraphConnectMode _connectMode;

    [ThemeExempt("connect grip radius in graph units - interaction geometry, not themed chrome")]
    private float _centerGripRadius = 12f;
    private float _perimeterHoverBand = 8f;

    /// <summary>Scroll the viewport while a pointer gesture sits near the canvas edge.</summary>
    public bool AutoPan
    {
        get => _autoPan;
        set => Set(ref _autoPan, value);
    }

    public bool AlignmentGuides
    {
        get => _alignmentGuides;
        set => Set(ref _alignmentGuides, value);
    }

    public CanvasDragMode CanvasDragMode
    {
        get => _canvasDragMode;
        set => Set(ref _canvasDragMode, value);
    }

    public bool Interactive
    {
        get => _interactive;
        set => Set(ref _interactive, value);
    }

    /// <summary>Where on a node a connection drag may start; see <see cref="GraphConnectMode"/>.</summary>
    public GraphConnectMode ConnectMode
    {
        get => _connectMode;
        set => Set(ref _connectMode, value);
    }

    /// <summary>
    /// The centre disc's radius in graph units, before it is capped against the node's own size.
    /// A disc wider than the node would leave no body to drag it by, so the cap, not this value,
    /// is what a small node actually gets.
    /// </summary>
    public float CenterGripRadius
    {
        get => _centerGripRadius;
        set
        {
            ThrowIfNotDrawable(value);
            Set(ref _centerGripRadius, value);
        }
    }

    /// <summary>How far inside the outline the connect band reaches, in graph units.</summary>
    public float PerimeterHoverBand
    {
        get => _perimeterHoverBand;
        set
        {
            ThrowIfNotDrawable(value);
            Set(ref _perimeterHoverBand, value);
        }
    }

    /// <summary>
    /// Validation lives here rather than on the control, so a consumer writing the group directly is
    /// held to the same contract. A zero or negative extent is not a smaller affordance, it is one
    /// that can never be hit — and a non-finite one poisons every distance test that reads it.
    /// </summary>
    private static void ThrowIfNotDrawable(float value, [CallerMemberName] string? name = null)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(name, value, "A connect affordance extent must be finite and positive.");
    }

    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection
    {
        get => _isValidConnection;
        set => Set(ref _isValidConnection, value);
    }

    public Func<GraphContextEventArgs, ContextMenu?>? CanvasContextMenu
    {
        get => _canvasContextMenu;
        set => Set(ref _canvasContextMenu, value);
    }
}

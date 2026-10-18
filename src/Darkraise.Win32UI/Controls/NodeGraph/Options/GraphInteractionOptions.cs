namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Theming;

/// <summary>How the pointer behaves on the canvas.</summary>
public sealed class GraphInteractionOptions : GraphOptionsGroup
{
    private bool _alignmentGuides = true;
    private CanvasDragMode _canvasDragMode = CanvasDragMode.Marquee;
    private bool _interactive = true;
    private Func<GraphConnection, bool>? _isValidConnection;
    private Func<GraphContextEventArgs, ContextMenu?>? _canvasContextMenu;
    private GraphConnectMode _connectMode;

    [ThemeExempt("connect grip radius in graph units - interaction geometry, not themed chrome")]
    private float _centerGripRadius = 12f;

    private bool _allowSelfReconnect;

    private float _reconnectDropRadius;

    /// <summary>Show and snap to helper lines against other visible nodes during node drag and resize. Default true.</summary>
    public bool AlignmentGuides
    {
        get => _alignmentGuides;
        set => Set(ref _alignmentGuides, value);
    }

    /// <summary>
    /// The plain-left-drag behaviour on blank canvas. Pan is always available regardless of the
    /// mode: Space + left drag, middle drag and right drag all pan; Ctrl + left drag pans in
    /// <see cref="CanvasDragMode.Pan"/> mode and toggles marquee membership in
    /// <see cref="CanvasDragMode.Marquee"/> mode.
    /// </summary>
    public CanvasDragMode CanvasDragMode
    {
        get => _canvasDragMode;
        set => Set(ref _canvasDragMode, value);
    }

    /// <summary>
    /// When false the graph is read-only: no dragging, connecting, marquee selection, node/edge
    /// selection or keyboard commands (delete, select-all, nudge). Pan, zoom and fit-view keep
    /// working, and every programmatic API (including <see cref="NodeGraph.DeleteSelection"/>,
    /// <see cref="NodeGraph.SelectAll"/>, <see cref="NodeGraph.ClearSelection"/>) is unaffected —
    /// this gates user interaction, not the API surface. Per-object Draggable/Connectable/Selectable
    /// flags are not written, so restoring this restores the consumer's configuration exactly.
    /// Interaction features added later are expected to honour this flag as they land.
    /// <para/>
    /// Locking also cancels an open inline label edit, discarding what was typed: a lock means the
    /// model must not change, and a commit is a change.
    /// <para/>
    /// Locking cancels whatever gesture is in flight. Without that the read-only promise is only
    /// half kept: the mouse-up handlers do not consult this flag, so a drag, resize or reconnect
    /// armed before the lock would still commit on release — while the keyboard guard swallows
    /// Escape, leaving the user no way to abandon it either.
    /// </summary>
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

    /// <summary>
    /// During a reconnect, an <see cref="GraphNode.AcceptsReconnect"/> node at the pinned end takes the drop, so the edge
    /// becomes or stays a self-edge. Fresh connections keep refusing self-connections. Default false.
    /// </summary>
    public bool AllowSelfReconnect
    {
        get => _allowSelfReconnect;
        set => Set(ref _allowSelfReconnect, value);
    }

    /// <summary>
    /// Screen pixels. During a reconnect, the <see cref="GraphNode.AcceptsReconnect"/> node with the nearest centre takes
    /// the drop, among those under the pointer and those whose centre lies within this reach (or within half their own
    /// short side, whichever is larger); the release point decides. Zero keeps the plain rule that the pointer must be
    /// inside the node: a small dot is otherwise a target of a few pixels.
    /// </summary>
    public float ReconnectDropRadius
    {
        get => _reconnectDropRadius;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(ReconnectDropRadius),
                    value,
                    "A reconnect drop radius must be finite and not negative."
                );
            Set(ref _reconnectDropRadius, value);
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

    /// <summary>
    /// Supplies the menu for a right-click (release without movement), built against what the
    /// pointer landed on. The canvas shows whatever comes back, the way DataGrid does for a cell: a
    /// consumer has no supported way to reach the owning window handle, so leaving it to raise the
    /// popup itself would make the notification unusable for the one thing it exists for.
    /// </summary>
    public Func<GraphContextEventArgs, ContextMenu?>? CanvasContextMenu
    {
        get => _canvasContextMenu;
        set => Set(ref _canvasContextMenu, value);
    }
}

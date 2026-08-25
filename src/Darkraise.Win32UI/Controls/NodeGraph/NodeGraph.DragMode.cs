namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

/// <summary>
/// What a plain left drag on blank canvas does. <see cref="Marquee"/> is the diagramming default
/// (drag to select, modifier to pan); <see cref="Pan"/> is the flow-editor behaviour every
/// consumer had before Spec 3, still selectable per graph.
/// </summary>
public enum CanvasDragMode
{
    Marquee,
    Pan,
}

public partial class NodeGraph
{
    /// <summary>
    /// The plain-left-drag behaviour on blank canvas. Pan is always available regardless of the
    /// mode: Space + left drag, middle drag and right drag all pan; Ctrl + left drag pans in
    /// <see cref="CanvasDragMode.Pan"/> mode and toggles marquee membership in
    /// <see cref="CanvasDragMode.Marquee"/> mode.
    /// </summary>
    public CanvasDragMode CanvasDragMode { get; set; } = CanvasDragMode.Marquee;

    /// <summary>
    /// A right press arms a pan and remembers that a release inside the click tolerance should
    /// open the menu instead. The menu used to open on press, which made a right drag impossible;
    /// consumers keep their menus, they appear on release.
    /// </summary>
    private bool _rightMenuPending;

    internal int ContextRequestCountForTests { get; private set; }

    /// <summary>
    /// Whether this press is a pan. The right button always pans (menu decided at release), the
    /// middle button always pans, and the left button pans under Space, when the graph is locked
    /// (nothing to select), or when the mode says so.
    /// </summary>
    private bool WantsPan(MouseButton button, bool space) =>
        button switch
        {
            MouseButton.Right => true,
            MouseButton.Middle => true,
            MouseButton.Left => space || !Interactive || CanvasDragMode == CanvasDragMode.Pan,
            _ => false,
        };

    private void BeginPan(MouseButton button, int screenX, int screenY)
    {
        _pressX = screenX;
        _pressY = screenY;
        _panOrigin = Viewport;
        _gestureButton = button;
        _rightMenuPending = button == MouseButton.Right;
        _mode = InteractionMode.Panning;
        CaptureMouse();
    }

    /// <summary>
    /// The end of a pan. A right release that never left the click tolerance is the context-menu
    /// gesture; the menu is raised AFTER the mode is cleared and the capture released, so a
    /// handler that re-enters the graph (or shows a modal popup) sees an idle canvas.
    /// </summary>
    private void EndPan(MouseButton button, int screenX, int screenY)
    {
        bool moved = ExceedsDragThreshold(screenX, screenY);
        bool menu = _rightMenuPending && button == MouseButton.Right && !moved;
        bool clear = button == MouseButton.Left && !moved && _pressClearedSelection;
        int pressX = _pressX;
        int pressY = _pressY;
        _rightMenuPending = false;
        _pressClearedSelection = false;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();

        // Reported at the PRESS point: that is where the user aimed, and the release may sit a
        // pixel or two away inside the click tolerance.
        if (menu)
        {
            ContextRequestCountForTests++;
            RaiseContextRequested(pressX, pressY);
            return;
        }

        if (clear)
            ClearSelection();
    }

    private static bool IsSpaceDown() => (NativeMethods.GetKeyState(VirtualKeys.Space) & 0x8000) != 0;
}

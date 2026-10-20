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
    /// A right press arms a pan and remembers that a release inside the click tolerance should
    /// open the menu instead. The menu used to open on press, which made a right drag impossible;
    /// consumers keep their menus, they appear on release.
    /// </summary>
    private bool _rightMenuPending;

    /// <summary>
    /// Set once the pointer has left the click tolerance during a pan. Sticky on purpose: a wheel
    /// notch mid-pan re-baselines the press point for the pan arithmetic, which would otherwise let
    /// a long right drag followed by a wheel and a release read as a click and open the menu.
    /// </summary>
    private bool _panMoved;

    /// <summary>
    /// Whether this press pans before anything under the pointer is considered. The right button
    /// always pans (menu decided at release), the middle button always pans, and the left button
    /// pans under Space or on a locked graph (nothing to select, so Shift has nothing to add to).
    /// A plain left press in Pan mode is NOT decided here: it must still reach the edge, grip,
    /// handle and annotation checks first, and pans only from blank canvas.
    /// </summary>
    private bool WantsPan(MouseButton button, bool space) =>
        button switch
        {
            MouseButton.Right => true,
            MouseButton.Middle => true,
            MouseButton.Left => !Options.Interaction.Interactive || space,
            _ => false,
        };

    private void BeginPan(MouseButton button, int screenX, int screenY)
    {
        _pressX = screenX;
        _pressY = screenY;
        _panOrigin = Viewport;
        _gestureButton = button;
        _rightMenuPending = button == MouseButton.Right;
        _panMoved = false;
        _mode = InteractionMode.Panning;
        CaptureMouse();
        ApplyCursor(Options.Cursors.Pan, HoveredHost);
    }

    /// <summary>
    /// The end of a pan. A right release that never left the click tolerance is the context-menu
    /// gesture; the menu is raised AFTER the mode is cleared and the capture released, so a
    /// handler that re-enters the graph (or shows a modal popup) sees an idle canvas.
    /// </summary>
    private void EndPan(MouseButton button, int screenX, int screenY)
    {
        bool moved = _panMoved || ExceedsDragThreshold(screenX, screenY);
        bool menu = _rightMenuPending && button == MouseButton.Right && !moved;
        bool clear = button == MouseButton.Left && !moved && _pressClearedSelection;
        int pressX = _pressX;
        int pressY = _pressY;
        _rightMenuPending = false;
        _panMoved = false;
        _pressClearedSelection = false;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();

        // Reported at the PRESS point: that is where the user aimed, and the release may sit a
        // pixel or two away inside the click tolerance.
        if (menu)
        {
            RaiseContextRequested(pressX, pressY);
            return;
        }

        if (clear)
            ClearSelection();
    }

    /// <summary>Ends a pan whose release is never coming. The viewport stays where the pan left it, and the press's
    /// context menu and click-to-clear are dropped: nothing was clicked.</summary>
    private void AbandonPan()
    {
        if (_mode != InteractionMode.Panning)
            return;

        _rightMenuPending = false;
        _panMoved = false;
        _pressClearedSelection = false;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
    }

    private static bool IsSpaceDown() => InputState.IsKeyDown(VirtualKeys.Space);
}

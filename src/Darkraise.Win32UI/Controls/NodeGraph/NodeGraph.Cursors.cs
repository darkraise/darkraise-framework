namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>The host the cursor was last written to, so the next write can put it back to Arrow.</summary>
    private GraphNodeHost? _cursorHost;

    /// <summary>The host of the hovered node, or null: what a gesture that starts from the hover state hands to <see cref="ApplyCursor"/>.</summary>
    private GraphNodeHost? HoveredHost => _hoveredNode is { } node ? HostFor(node) : null;

    /// <summary>
    /// Write a cursor to the canvas and to the host under the pointer, then apply it at once when a
    /// gesture holds the capture. Both controls get it because the two split the affordances: a
    /// port straddles the node's edge, so its outer half is over the canvas while its inner half and
    /// the whole centre disc are over the host, and WM_SETCURSOR reads whichever control the pointer
    /// is deepest in. The host written last is reset first, so a move from one node's port straight
    /// onto another's body does not strand a hand cursor behind it.
    /// </summary>
    private void ApplyCursor(GraphCursor cursor, GraphNodeHost? host)
    {
        Cursor = cursor.Type;
        CustomCursor = cursor.Custom;

        if (_cursorHost is { } previous && !ReferenceEquals(previous, host))
        {
            previous.Cursor = CursorType.Arrow;
            previous.CustomCursor = null;
        }

        if (host is not null)
        {
            host.Cursor = cursor.Type;
            host.CustomCursor = cursor.Custom;
        }

        _cursorHost = host;

        // Windows sends no WM_SETCURSOR while the mouse is captured, and every gesture captures.
        (OwnerWindow ?? FindOwnerWindow())?.RefreshCursor();
    }

    /// <summary>Resolve and write the at-rest cursor for a canvas point; the targets go back to the caller so hover can compare them.</summary>
    private HoverTargets ApplyHoverCursor(int x, int y)
    {
        var targets = ResolveHoverTargets(x, y);
        ApplyCursor(ResolveHoverCursor(x, y, targets), targets.Node is null ? null : HostFor(targets.Node));
        return targets;
    }

    /// <summary>
    /// The at-rest cursor for whatever is under the pointer's last position. Every gesture end and
    /// every prune comes here, before the capture is released so the refresh still reaches the
    /// screen; the next real move re-resolves anyway.
    /// </summary>
    private void RestoreCursor() => ApplyHoverCursor(_lastPointerX, _lastPointerY);

    /// <summary>
    /// The at-rest cursor for a point, in the order the press path tests the same things. The
    /// overlay's buttons and the minimap are hit-test targets of their own and carry their own
    /// cursors; a pointer resolved to another overlay child (a toolbar's reach strip) is over
    /// chrome, not canvas, and reads Idle.
    /// </summary>
    private GraphCursor ResolveHoverCursor(int x, int y, in HoverTargets targets)
    {
        var cursors = Options.Cursors;
        if (targets.OverlayChild is not null)
            return cursors.Idle;

        // A locked graph offers nothing to press but a pan, and the pan cursor arrives with the press.
        if (!Options.Interaction.Interactive)
            return cursors.Idle;

        if (targets.Handle is not null)
            return cursors.Port;
        if (targets.Edge is not null)
            return cursors.Edge;
        if (targets.Connect is not null)
            return cursors.Port;
        if (targets.Node is not null)
            return cursors.NodeHover;
        return cursors.Idle;
    }
}

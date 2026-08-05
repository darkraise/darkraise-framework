namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public partial class NodeGraph
{
    private GraphOverlayLayer? _overlay;

    internal GraphOverlayLayer Overlay => _overlay ??= CreateOverlay();

    internal GraphOverlayLayer OverlayForTests => Overlay;

    private GraphOverlayLayer CreateOverlay()
    {
        var layer = new GraphOverlayLayer();
        _overlay = layer;
        Add(layer);
        return layer;
    }

    /// <summary>
    /// The overlay spans the whole canvas so its children can be placed anywhere in canvas-local
    /// coordinates. It is re-raised to the end of Children because HitTestEngine picks in reverse
    /// insertion order and ignores PaintOnTop — a node host added later would otherwise be picked
    /// in front of chrome that paints above it.
    /// </summary>
    private void SyncOverlayBounds()
    {
        var overlay = Overlay;
        overlay.X = 0;
        overlay.Y = 0;
        overlay.Width = Width;
        overlay.Height = Height;
        BringToFront(overlay);
    }
}

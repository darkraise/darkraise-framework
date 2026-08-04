namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>What the pointer is currently doing. One state machine owns every drag.</summary>
    internal enum InteractionMode
    {
        None,
        Panning,
        PressPending,
        DraggingNodes,
        Marquee,
        Connecting,
    }

    private InteractionMode _mode = InteractionMode.None;

    private int _pressX;

    private int _pressY;

    private GraphViewport _panOrigin;

    internal InteractionMode CurrentModeForTests => _mode;

    /// <summary>Test seam: drive the wheel path without a live window to synthesise real wheel args.</summary>
    internal bool OnMouseWheelForTests(int delta, int x, int y) => HandleWheel(delta, x, y);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button is not (MouseButton.Left or MouseButton.Middle))
            return;

        _pressX = x;
        _pressY = y;
        _panOrigin = Viewport;
        _mode = InteractionMode.Panning;
        CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_mode != InteractionMode.Panning)
            return;

        SetViewport(_panOrigin with { X = _panOrigin.X + (x - _pressX), Y = _panOrigin.Y + (y - _pressY) });
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (_mode == InteractionMode.None)
            return;

        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }

    protected internal override bool OnMouseWheel(in MouseWheelEventArgs e)
    {
        var (localX, localY) = Core.CoordinateMapper.FromWindow(this, e.X, e.Y);
        return HandleWheel(e.Delta, (int)localX, (int)localY);
    }

    private bool HandleWheel(int delta, int x, int y)
    {
        if (delta == 0)
            return false;

        // One notch is 120; scale multiplicatively so zooming is symmetric in and out.
        float factor = MathF.Pow(1.0015f, delta);
        ZoomAt(x, y, Viewport.Zoom * factor);

        // Wheel events reach here by hit test, not by capture, so they land mid-pan too. The
        // invariant OnMouseMove relies on is that _panOrigin plus the delta from _pressX/_pressY
        // to the current pointer always describes the intended viewport — a wheel changes the
        // viewport out from under that invariant, so both halves must be re-baselined together.
        if (_mode == InteractionMode.Panning)
        {
            _panOrigin = Viewport;
            _pressX = x;
            _pressY = y;
        }

        return true;
    }
}

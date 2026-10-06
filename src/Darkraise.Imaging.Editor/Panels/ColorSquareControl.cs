using System.ComponentModel;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The saturation/value plane for a fixed hue. The hue itself is read from <see cref="State"/> at
/// paint time and never written here — hue picking is <see cref="HueStripControl"/>'s job, and a pick
/// on this control writes S and V through <see cref="ColorState.SetFromHsv"/> with the current hue
/// passed straight through, so dragging here can never move it.
/// </summary>
internal sealed class ColorSquareControl : Control
{
    // Filling every pixel individually is one Direct2D fill call per pixel — for a 200x200 square
    // that's 40000 calls per frame during a drag. A 2px band cuts that 4x with no visible banding.
    private const int BandStep = 2;

    public ColorSquareControl()
    {
        Cursor = CursorType.Hand;
    }

    private ColorState? _state;

    /// <summary>
    /// The colour this square reads its hue from and writes S/V into. Repaints whenever ANY of its
    /// properties change, not just the ones this control itself writes — a hue change made in the
    /// sibling <see cref="HueStripControl"/> must move this square's background too.
    /// </summary>
    public ColorState? State
    {
        get => _state;
        set
        {
            if (ReferenceEquals(_state, value))
                return;
            if (_state is not null)
                _state.PropertyChanged -= OnStateChanged;
            _state = value;
            if (_state is not null)
                _state.PropertyChanged += OnStateChanged;
            Invalidate();
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e) => Invalidate();

    protected override void OnDisposing()
    {
        if (_state is not null)
            _state.PropertyChanged -= OnStateChanged;
        base.OnDisposing();
    }

    /// <summary>
    /// Saturation (across, 0 at left) and value (down, inverted — 1 at top) for a pixel in this
    /// control's own coordinate space, clamped to the square rather than extrapolated beyond it.
    /// Pure: painting and picking both read the same mapping, so they can never disagree.
    /// </summary>
    internal (double S, double V) ValueAt(int x, int y)
    {
        double w = Math.Max(1, Width - 1);
        double h = Math.Max(1, Height - 1);
        double s = Math.Clamp(x / w, 0.0, 1.0);
        double v = Math.Clamp(1.0 - y / h, 0.0, 1.0);
        return (s, v);
    }

    private void Pick(int x, int y)
    {
        if (State is not { } state)
            return;
        var (s, v) = ValueAt(x, y);
        state.SetFromHsv(state.H, s * 100, v * 100);
    }

    internal void PickForTest(int x, int y) => Pick(x, y);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        double hue = State?.H ?? 0;
        for (int by = contentArea.Y; by < contentArea.Bottom; by += BandStep)
        {
            int bandHeight = Math.Min(BandStep, contentArea.Bottom - by);
            for (int bx = contentArea.X; bx < contentArea.Right; bx += BandStep)
            {
                int bandWidth = Math.Min(BandStep, contentArea.Right - bx);
                // ValueAt divides by Width/Height (the control's own bounds, matching what
                // OnMouseDown's local coordinates are measured against) — NOT contentArea's own
                // width/height. Feeding it control-local bx/by here, rather than content-relative
                // bx - contentArea.X, keeps painting and picking on the same coordinate space even
                // if this control is ever given non-zero Padding.
                var (s, v) = ValueAt(bx, by);
                var color = ColorMath.HsvToRgb(new Hsv(hue, s * 100, v * 100));
                ctx.FillRectangle(bx, by, bandWidth, bandHeight, color);
            }
        }
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        // Without an explicit capture, the drag stops tracking the instant the pointer leaves this
        // control's small bounds — WM_MOUSEMOVE keeps going to whatever HWND is now under the cursor.
        CaptureMouse();
        Pick(x, y);
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            Pick(x, y);
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && HasMouseCapture)
            ReleaseMouseCapture();
    }
}

/// <summary>
/// A vertical hue strip: y maps to hue across the full 0-360 circle. Writes only H through
/// <see cref="ColorState.SetFromHsv"/>, leaving S and V exactly as <see cref="ColorSquareControl"/>
/// left them.
/// </summary>
public sealed class HueStripControl : Control
{
    private const int BandStep = 2;

    public HueStripControl()
    {
        Cursor = CursorType.Hand;
    }

    private ColorState? _state;

    /// <summary>The colour this strip writes hue into. Repaints whenever any of its properties change.</summary>
    public ColorState? State
    {
        get => _state;
        set
        {
            if (ReferenceEquals(_state, value))
                return;
            if (_state is not null)
                _state.PropertyChanged -= OnStateChanged;
            _state = value;
            if (_state is not null)
                _state.PropertyChanged += OnStateChanged;
            Invalidate();
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e) => Invalidate();

    protected override void OnDisposing()
    {
        if (_state is not null)
            _state.PropertyChanged -= OnStateChanged;
        base.OnDisposing();
    }

    /// <summary>Hue (0-360) for a y in this control's own coordinate space, clamped to the strip.</summary>
    internal double HueAt(int y)
    {
        double h = Math.Max(1, Height - 1);
        return Math.Clamp(y / h, 0.0, 1.0) * 360.0;
    }

    private void Pick(int y)
    {
        if (State is not { } state)
            return;
        state.SetFromHsv(HueAt(y), state.S, state.V);
    }

    internal void PickForTest(int y) => Pick(y);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        for (int by = contentArea.Y; by < contentArea.Bottom; by += BandStep)
        {
            int bandHeight = Math.Min(BandStep, contentArea.Bottom - by);
            // HueAt divides by Height (the control's own bounds) — see the matching comment in
            // ColorSquareControl.OnPaintContent.
            var color = ColorMath.HueColor(HueAt(by));
            ctx.FillRectangle(contentArea.X, by, contentArea.Width, bandHeight, color);
        }
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        CaptureMouse();
        Pick(y);
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            Pick(y);
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && HasMouseCapture)
            ReleaseMouseCapture();
    }
}

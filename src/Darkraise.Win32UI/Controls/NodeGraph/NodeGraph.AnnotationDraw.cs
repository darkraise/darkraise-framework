namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("size an annotation gets from a click without a drag, in graph units")]
    internal const float DefaultAnnotationWidth = 200f;

    [ThemeExempt("size an annotation gets from a click without a drag, in graph units")]
    internal const float DefaultAnnotationHeight = 120f;

    [ThemeExempt("dash length of the pending annotation outline, in screen pixels")]
    private const float PendingAnnotationDashLength = 4f;

    [ThemeExempt("pending annotation outline weight in screen pixels")]
    private const float PendingAnnotationBorderWidth = 1f;

    private bool _drawAnnotationArmed;

    private int _drawCurrentX;

    private int _drawCurrentY;

    /// <summary>Sticky once the sweep leaves the click tolerance: auto-pan may shift the press point afterwards.</summary>
    private bool _drawMoved;

    /// <summary>Raised with the rectangle the user swept out (or the default size on a click). The host creates the annotation.</summary>
    public event EventHandler<GraphAnnotationDrawnEventArgs>? AnnotationDrawn;

    /// <summary>Whether the next left press will draw an annotation rather than select or pan.</summary>
    public bool IsDrawAnnotationArmed => _drawAnnotationArmed;

    /// <summary>
    /// Arm a one-shot draw: the next left press-drag-release, on blank canvas or over a node,
    /// raises <see cref="AnnotationDrawn"/> and the mode clears. A press without a drag reports a
    /// 200 x 120 rectangle at the press point. Escape or <see cref="CancelDrawAnnotation"/> disarms.
    /// A locked graph never arms: it could not create what the gesture reports.
    /// </summary>
    public void BeginDrawAnnotation()
    {
        if (!Options.Interaction.Interactive)
            return;
        CancelActiveGesture();
        _drawAnnotationArmed = true;
    }

    public void CancelDrawAnnotation()
    {
        _drawAnnotationArmed = false;
        if (_mode == InteractionMode.DrawingAnnotation)
        {
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            Invalidate();
        }
    }

    private void BeginAnnotationDraw(int screenX, int screenY)
    {
        _drawAnnotationArmed = false;
        _drawMoved = false;
        _pressX = _drawCurrentX = screenX;
        _pressY = _drawCurrentY = screenY;
        _gestureButton = MouseButton.Left;
        _mode = InteractionMode.DrawingAnnotation;
        CaptureMouse();
    }

    private void UpdateAnnotationDraw(int screenX, int screenY)
    {
        _drawCurrentX = screenX;
        _drawCurrentY = screenY;
        _drawMoved |= ExceedsDragThreshold(screenX, screenY);
        Invalidate();
    }

    private void EndAnnotationDraw(int screenX, int screenY)
    {
        bool moved = _drawMoved || ExceedsDragThreshold(screenX, screenY);
        var a = ScreenToGraph(_pressX, _pressY);
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
        Invalidate();

        GraphBounds bounds;
        if (moved)
        {
            var b = ScreenToGraph(screenX, screenY);
            float x = MathF.Min(a.X, b.X);
            float y = MathF.Min(a.Y, b.Y);
            bounds = new GraphBounds(x, y, MathF.Max(1f, MathF.Abs(b.X - a.X)), MathF.Max(1f, MathF.Abs(b.Y - a.Y)));
        }
        else
        {
            bounds = new GraphBounds(a.X, a.Y, DefaultAnnotationWidth, DefaultAnnotationHeight);
        }

        AnnotationDrawn?.Invoke(this, new GraphAnnotationDrawnEventArgs(bounds));
    }

    /// <summary>Screen-space, foreground pass: the rectangle the pointer is sweeping out.</summary>
    private void PaintPendingAnnotation(IDrawingContext ctx)
    {
        float x = MathF.Min(_pressX, _drawCurrentX);
        float y = MathF.Min(_pressY, _drawCurrentY);
        float w = MathF.Abs(_drawCurrentX - _pressX);
        float h = MathF.Abs(_drawCurrentY - _pressY);
        ctx.FillRectangle(x, y, w, h, Tokens.SelectionFill);
        ctx.DrawRectangle(
            x,
            y,
            w,
            h,
            Tokens.Primary.Base,
            PendingAnnotationBorderWidth,
            DashStyle.Dash(PendingAnnotationDashLength, PendingAnnotationDashLength)
        );
    }
}

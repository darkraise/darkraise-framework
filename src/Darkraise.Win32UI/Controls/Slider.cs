namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Slider : Control
{
    public Slider() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private double _value;
    private const int TrackHeight = 4;
    private const int ThumbDiameter = 16;
    private const int ThumbRadius = ThumbDiameter / 2;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value) return;
            _value = clamped;
            ValueChanged?.Invoke(_value);
            Invalidate();
        }
    }

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public double Step { get; set; } = 1;

    public event Action<double>? ValueChanged;

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        PaintTrackAndThumb(ctx, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        PaintTrackAndThumb(e.Context, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height);

        // Focus ring (HWND fallback — around thumb)
        if (IsFocused)
        {
            var w = (float)e.ClipBounds.Width;
            var h = (float)e.ClipBounds.Height;
            var trackLeft = (float)ThumbRadius;
            var trackRight = w - ThumbRadius;
            var trackWidth = trackRight - trackLeft;
            var thumbCenterX = trackLeft + (trackWidth > 0
                ? trackWidth * (float)((_value - Min) / Math.Max(Max - Min, double.Epsilon))
                : 0f);
            var thumbX = thumbCenterX - ThumbRadius;
            var thumbY = (h - ThumbDiameter) / 2f;
            e.Context.DrawEllipse(thumbX - 2, thumbY - 2, ThumbDiameter + 4, ThumbDiameter + 4,
                Tokens.Primary.Base, 2f);
        }
    }

    private void PaintTrackAndThumb(IDrawingContext ctx, float ox, float oy, float w, float h)
    {
        // Track — centered vertically
        var trackY = oy + (h - TrackHeight) / 2f;
        var trackLeft = ox + ThumbRadius;
        var trackRight = ox + w - ThumbRadius;
        var trackWidth = trackRight - trackLeft;

        // Background track (pill-shaped)
        var trackRadius = TrackHeight / 2f;
        ctx.FillRoundedRect(trackLeft, trackY, trackWidth, TrackHeight, trackRadius, Tokens.Surface2);

        // Filled portion (left of thumb) — round left end only
        if (trackWidth > 0)
        {
            var range = Max - Min;
            var fraction = range > 0 ? (float)((_value - Min) / range) : 0f;
            var fillW = trackWidth * fraction;
            if (fillW > 0)
                ctx.FillRoundedRectSides(trackLeft, trackY, fillW, TrackHeight, trackRadius,
                    Tokens.Primary.Base, roundLeft: true, roundRight: false);
        }

        // Thumb circle
        var thumbCenterX = trackLeft + (trackWidth > 0
            ? trackWidth * (float)((_value - Min) / Math.Max(Max - Min, double.Epsilon))
            : 0f);
        var thumbX = thumbCenterX - ThumbRadius;
        var thumbY = oy + (h - ThumbDiameter) / 2f;

        Color thumbFill;
        Color thumbBorder;
        if (!Enabled)
        {
            thumbFill = Tokens.Surface2;
            thumbBorder = Tokens.Border;
        }
        else if (IsPressed)
        {
            thumbFill = Tokens.Background;
            thumbBorder = Tokens.Primary.Pressed;
        }
        else if (IsHovered)
        {
            thumbFill = Tokens.Background;
            thumbBorder = Tokens.Primary.Hover;
        }
        else
        {
            thumbFill = Tokens.Background;
            thumbBorder = Tokens.Primary.Base;
        }

        ctx.FillEllipse(thumbX, thumbY, ThumbDiameter, ThumbDiameter, thumbFill);
        ctx.DrawEllipse(thumbX, thumbY, ThumbDiameter, ThumbDiameter, thumbBorder, 2f);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            NativeMethods.SetCapture(Handle);
            UpdateValueFromX(x);
        }
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateValueFromX(x);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
            NativeMethods.ReleaseCapture();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    private void UpdateValueFromX(int x)
    {
        var trackLeft = ThumbRadius;
        var trackRight = Width - ThumbRadius;
        var trackWidth = trackRight - trackLeft;
        if (trackWidth <= 0) return;

        var fraction = Math.Clamp((double)(x - trackLeft) / trackWidth, 0, 1);
        var rawValue = Min + fraction * (Max - Min);
        var stepped = Step > 0 ? Math.Round(rawValue / Step) * Step : rawValue;
        Value = Math.Clamp(stepped, Min, Max);
    }

    public override Size MeasureOverride(Size available)
    {
        var w = Width > 0 ? Width : available.Width;
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        return new Size(w, h);
    }
}

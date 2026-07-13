namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Slider : Control
{
    public Slider()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private double _value;
    private double? _preDragValue;
    private const int TrackHeight = 4;
    private const int ThumbDiameter = 16;
    private const int ThumbRadius = ThumbDiameter / 2;
    private const int ThumbStroke = 1;
    private const int ThumbInset = ThumbRadius + ThumbStroke / 2;
    private const int DefaultWidth = 200;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkEscape = 0x1B;
    private const int VkShift = 0x10;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value)
                return;
            _value = clamped;
            ValueChanged?.Invoke(_value);
            Invalidate();
        }
    }

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public double Step { get; set; } = 1;
    public SliderThumbShape ThumbShape { get; set; } = SliderThumbShape.Circle;

    public event Action<double>? ValueChanged;

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        PaintTrackAndThumb(ctx, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
    }

    private void PaintTrackAndThumb(IDrawingContext ctx, float ox, float oy, float w, float h)
    {
        // Track — centered vertically, inset accounts for thumb stroke overshoot
        var trackY = oy + (h - TrackHeight) / 2f;
        var trackLeft = ox + ThumbInset;
        var trackRight = ox + w - ThumbInset;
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
                ctx.FillRoundedRectSides(
                    trackLeft,
                    trackY,
                    fillW,
                    TrackHeight,
                    trackRadius,
                    Tokens.Primary.Base,
                    roundLeft: true,
                    roundRight: false
                );
        }

        // Thumb
        var thumbCenterX =
            trackLeft + (trackWidth > 0 ? trackWidth * (float)((_value - Min) / Math.Max(Max - Min, double.Epsilon)) : 0f);
        var thumbCenterY = oy + h / 2f;

        Color thumbFill;
        Color thumbBorder;
        if (IsPressed)
        {
            thumbFill = Tokens.Primary.Pressed;
            thumbBorder = Tokens.Surface3;
        }
        else if (IsHovered)
        {
            thumbFill = Tokens.Primary.Hover;
            thumbBorder = Tokens.Surface3;
        }
        else
        {
            thumbFill = Tokens.Primary.Base;
            thumbBorder = Tokens.Surface3;
        }

        PaintThumb(ctx, thumbCenterX, thumbCenterY, thumbFill, thumbBorder);
    }

    private void PaintThumb(IDrawingContext ctx, float cx, float cy, Color fill, Color border)
    {
        switch (ThumbShape)
        {
            case SliderThumbShape.Circle:
            {
                float x = cx - ThumbRadius;
                float y = cy - ThumbRadius;
                ctx.FillEllipse(x, y, ThumbDiameter, ThumbDiameter, border);
                ctx.FillEllipse(
                    x + ThumbStroke,
                    y + ThumbStroke,
                    ThumbDiameter - 2 * ThumbStroke,
                    ThumbDiameter - 2 * ThumbStroke,
                    fill
                );
                break;
            }

            case SliderThumbShape.RoundedRect:
            {
                const float tw = 20f,
                    th = 14f,
                    r = 4f;
                float x = cx - tw / 2f;
                float y = cy - th / 2f;
                ctx.FillRoundedRectWithBorder(x, y, tw, th, r, fill, border, ThumbStroke);
                break;
            }

            case SliderThumbShape.Square:
            {
                const float s = 14f,
                    r = 2f;
                float x = cx - s / 2f;
                float y = cy - s / 2f;
                ctx.FillRoundedRectWithBorder(x, y, s, s, r, fill, border, ThumbStroke);
                break;
            }

            case SliderThumbShape.Diamond:
            {
                const float s = 12f;

                int ax = 0,
                    ay = 0;
                Control? c = this;
                while (c is not null && c is not Window)
                {
                    ax += c.X;
                    ay += c.Y;
                    c = c.Parent;
                }
                float absCx = ax + cx,
                    absCy = ay + cy;

                var state = ctx.SaveState();
                ctx.ResetTransform();
                ctx.Rotate(45f);
                ctx.Translate(absCx, absCy);

                ctx.FillRoundedRectWithBorder(-s / 2f, -s / 2f, s, s, 2f, fill, border, ThumbStroke);
                ctx.RestoreState(state);
                break;
            }

            case SliderThumbShape.Line:
            {
                const float tw = 6f,
                    th = 20f,
                    r = 3f;
                float x = cx - tw / 2f;
                float y = cy - th / 2f;
                ctx.FillRoundedRectWithBorder(x, y, tw, th, r, fill, border, ThumbStroke);
                break;
            }
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            _preDragValue = _value; // range-pickers.md:90-91 — Esc during this drag restores this
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            else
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
        {
            _preDragValue = null;
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
        }
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    /// <summary>range-pickers.md:84-91 — Left/Down = −Step, Right/Up = +Step, Shift+arrow and
    /// PageUp/PageDown = 10×Step, Home/End = Min/Max; Esc during a drag restores the pre-drag
    /// value. Reads the live Shift state and forwards to the explicit-shift overload below.</summary>
    protected internal override bool OnKeyDown(int keyCode) =>
        OnKeyDown(keyCode, (NativeMethods.GetKeyState(VkShift) & 0x8000) != 0);

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.HandleTabKey"/>: <c>GetKeyState</c> reads
    /// the live keyboard and isn't settable from a test, so the actual key logic takes an
    /// explicit <paramref name="shift"/> instead of reading it itself.
    /// </summary>
    internal bool OnKeyDown(int keyCode, bool shift)
    {
        if (keyCode == VkEscape)
        {
            if (_preDragValue is not { } preDrag)
                return base.OnKeyDown(keyCode);

            Value = preDrag;
            _preDragValue = null;
            IsPressed = false;
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
            InvalidateBoxStyle();
            return true;
        }

        double step = Step > 0 ? Step : 1;
        double bigStep = step * 10;

        switch (keyCode)
        {
            case VkLeft:
            case VkDown:
                Value -= shift ? bigStep : step;
                return true;
            case VkRight:
            case VkUp:
                Value += shift ? bigStep : step;
                return true;
            case VkPageUp:
                Value += bigStep;
                return true;
            case VkPageDown:
                Value -= bigStep;
                return true;
            case VkHome:
                Value = Min;
                return true;
            case VkEnd:
                Value = Max;
                return true;
        }

        return base.OnKeyDown(keyCode);
    }

    private void UpdateValueFromX(int x)
    {
        var trackLeft = ThumbInset;
        var trackRight = Width - ThumbInset;
        var trackWidth = trackRight - trackLeft;
        if (trackWidth <= 0)
            return;

        var fraction = Math.Clamp((double)(x - trackLeft) / trackWidth, 0, 1);
        var rawValue = Min + fraction * (Max - Min);
        var stepped = Step > 0 ? Math.Round(rawValue / Step) * Step : rawValue;
        Value = Math.Clamp(stepped, Min, Max);
    }

    public override Size MeasureOverride(Size available)
    {
        var w =
            Width > 0 ? Width
            : available.Width < int.MaxValue / 2 ? available.Width
            : DefaultWidth;
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        return new Size(w, h);
    }
}

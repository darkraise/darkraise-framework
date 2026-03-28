namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Slider : Control
{
    public Slider() { Cursor = CursorType.Hand; }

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

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = (float)e.ClipBounds.Width;
        var h = (float)e.ClipBounds.Height;
        var radius = Tokens.RadiusSm;

        // Track — centered vertically
        var trackY = (h - TrackHeight) / 2f;
        var trackLeft = (float)ThumbRadius;
        var trackRight = w - ThumbRadius;
        var trackWidth = trackRight - trackLeft;

        // Background track
        GdiPlusRenderer.FillRoundedRect(e.Graphics, trackLeft, trackY, trackWidth, TrackHeight, radius, Tokens.Surface2);

        // Filled portion (left of thumb)
        if (trackWidth > 0)
        {
            var range = Max - Min;
            var fraction = range > 0 ? (float)((_value - Min) / range) : 0f;
            var fillW = trackWidth * fraction;
            if (fillW > 0)
                GdiPlusRenderer.FillRoundedRect(e.Graphics, trackLeft, trackY, fillW, TrackHeight, radius, Tokens.Primary.Base);
        }

        // Thumb circle
        var thumbCenterX = trackLeft + (trackWidth > 0
            ? trackWidth * (float)((_value - Min) / Math.Max(Max - Min, double.Epsilon))
            : 0f);
        var thumbX = thumbCenterX - ThumbRadius;
        var thumbY = (h - ThumbDiameter) / 2f;

        Color thumbFill;
        if (!Enabled)
            thumbFill = Tokens.Surface2;
        else if (IsPressed)
            thumbFill = Tokens.Primary.Pressed;
        else if (IsHovered)
            thumbFill = Tokens.Primary.Hover;
        else
            thumbFill = Tokens.Surface1;

        GdiPlusRenderer.FillEllipse(e.Graphics, thumbX, thumbY, ThumbDiameter, ThumbDiameter, thumbFill);
        GdiPlusRenderer.DrawEllipse(e.Graphics, thumbX, thumbY, ThumbDiameter, ThumbDiameter, Tokens.Border);
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            NativeMethods.SetCapture(Handle);
            UpdateValueFromX(x);
        }
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateValueFromX(x);
    }

    protected override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
            NativeMethods.ReleaseCapture();
    }

    protected override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }
    protected override void OnMouseLeave() { base.OnMouseLeave(); Invalidate(); }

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

namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// 360-degree angle selector — mirrors the web template's
/// <c>&lt;AngleSlider&gt;</c>. Renders a circular track with a draggable
/// thumb; the angle from centre to thumb sets <see cref="ValueDegrees"/>.
/// </summary>
public class AngleSlider : Control
{
    public AngleSlider()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    public float ValueDegrees { get; set; }
    public event System.Action<float>? ValueChanged;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int size = System.Math.Min(contentArea.Width, contentArea.Height);
        int cx = contentArea.X + contentArea.Width / 2;
        int cy = contentArea.Y + contentArea.Height / 2;
        int r = size / 2 - 4;

        // Track
        ctx.DrawEllipse(cx - r, cy - r, r * 2, r * 2, Tokens.Border, 2f);

        // Thumb
        float rad = ValueDegrees * System.MathF.PI / 180f;
        int tx = cx + (int)(System.MathF.Cos(rad) * r);
        int ty = cy + (int)(System.MathF.Sin(rad) * r);
        ctx.FillEllipse(tx - 6, ty - 6, 12, 12, Tokens.Primary.Base);

        // Centre dot
        ctx.FillEllipse(cx - 2, cy - 2, 4, 4, Tokens.ForegroundMuted);
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : 80, HasExplicitHeight ? Height : 80);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        UpdateAngle(x, y);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed)
            UpdateAngle(x, y);
    }

    private void UpdateAngle(int x, int y)
    {
        int cx = Width / 2;
        int cy = Height / 2;
        float a = System.MathF.Atan2(y - cy, x - cx) * 180f / System.MathF.PI;
        ValueDegrees = (a + 360f) % 360f;
        ValueChanged?.Invoke(ValueDegrees);
        Invalidate();
    }
}

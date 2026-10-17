namespace Darkraise.Win32UI.Layout;

/// <summary>
/// Absolute positioning layout — the WPF <c>Canvas</c> equivalent. Each child is
/// placed at its <see cref="SetPosition"/> coordinates and sized to its desired
/// (or explicit) size. Left/Top anchor from the top-left; Right/Bottom anchor
/// from the opposite edge. Setting both Left and Right (or Top and Bottom)
/// stretches the child between the two edges.
/// </summary>
public class CanvasLayout : ILayoutManager
{
    public readonly record struct CanvasPosition(float? Left, float? Top, float? Right, float? Bottom);

    private readonly Dictionary<Controls.Control, CanvasPosition> _positions = [];

    public void SetPosition(
        Controls.Control control,
        float? left = null,
        float? top = null,
        float? right = null,
        float? bottom = null
    ) => _positions[control] = new CanvasPosition(left, top, right, bottom);

    public CanvasPosition GetPosition(Controls.Control control) => _positions.GetValueOrDefault(control, default);

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        // Canvas does not size to its children in WPF, but in retained mode an
        // unsized canvas would collapse — so report the bounding extent of the
        // placed children. An explicit Width/Height on the host overrides this.
        int extentW = 0,
            extentH = 0;
        foreach (var child in children)
        {
            if (!child.Visible)
                continue;
            var desired = MarginMath.Grow(child.Measure(new Size(int.MaxValue, int.MaxValue)), child.Margin);
            var pos = GetPosition(child);
            int left = (int)(pos.Left ?? 0);
            int top = (int)(pos.Top ?? 0);
            extentW = Math.Max(extentW, left + desired.Width);
            extentH = Math.Max(extentH, top + desired.Height);
        }

        return new Size(extentW + padding.Horizontal, extentH + padding.Vertical);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int areaX = bounds.X + padding.Left;
        int areaY = bounds.Y + padding.Top;
        int areaW = Math.Max(bounds.Width - padding.Horizontal, 0);
        int areaH = Math.Max(bounds.Height - padding.Vertical, 0);

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            var margin = child.Margin;
            var desired = child.Measure(MarginMath.Shrink(new Size(areaW, areaH), margin));
            var pos = GetPosition(child);

            int w = desired.Width;
            int h = desired.Height;
            int x;
            int y;

            if (pos.Left.HasValue && pos.Right.HasValue)
            {
                x = (int)pos.Left.Value + margin.Left;
                w = Math.Max(areaW - (int)pos.Left.Value - (int)pos.Right.Value - margin.Horizontal, 0);
            }
            else if (pos.Right.HasValue)
            {
                x = areaW - (int)pos.Right.Value - margin.Right - w;
            }
            else
            {
                x = (int)(pos.Left ?? 0) + margin.Left;
            }

            if (pos.Top.HasValue && pos.Bottom.HasValue)
            {
                y = (int)pos.Top.Value + margin.Top;
                h = Math.Max(areaH - (int)pos.Top.Value - (int)pos.Bottom.Value - margin.Vertical, 0);
            }
            else if (pos.Bottom.HasValue)
            {
                y = areaH - (int)pos.Bottom.Value - margin.Bottom - h;
            }
            else
            {
                y = (int)(pos.Top ?? 0) + margin.Top;
            }

            child.ArrangeOverride(new Rectangle(areaX + x, areaY + y, w, h));
        }
    }
}

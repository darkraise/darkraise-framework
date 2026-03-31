namespace Darkraise.Win32UI.Layout;

public class FlowLayout(int hSpacing = 4, int vSpacing = 4) : ILayoutManager
{
    public int HSpacing { get; } = hSpacing;
    public int VSpacing { get; } = vSpacing;

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int maxW = available.Width - padding.Horizontal;
        int rowHeight = 0, x = 0, totalHeight = 0;

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            var size = child.MeasureOverride(new Size(maxW, int.MaxValue));
            var m = child.Margin;
            int itemW = size.Width + m.Horizontal;
            int itemH = size.Height + m.Vertical;

            if (x > 0 && x + itemW > maxW)
            {
                totalHeight += rowHeight + VSpacing;
                x = 0;
                rowHeight = 0;
            }

            x += itemW + HSpacing;
            rowHeight = Math.Max(rowHeight, itemH);
        }

        totalHeight += rowHeight + padding.Vertical;
        return new Size(available.Width, totalHeight);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int maxW = bounds.Width - padding.Horizontal;
        int x = 0, y = 0, rowHeight = 0;

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            var size = child.MeasureOverride(new Size(maxW, int.MaxValue));
            var m = child.Margin;
            int itemW = size.Width + m.Horizontal;

            if (x > 0 && x + itemW > maxW)
            {
                y += rowHeight + VSpacing;
                x = 0;
                rowHeight = 0;
            }

            child.ArrangeOverride(new Rectangle(
                padding.Left + x + m.Left, padding.Top + y + m.Top,
                size.Width, size.Height));

            x += itemW + HSpacing;
            rowHeight = Math.Max(rowHeight, size.Height + m.Vertical);
        }
    }
}

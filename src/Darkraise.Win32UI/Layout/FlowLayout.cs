namespace Darkraise.Win32UI.Layout;

/// <summary>
/// Wrapping flow layout — the WrapPanel equivalent. Children flow along the
/// main axis (set by <see cref="Orientation"/>) and wrap to a new line/column
/// once the current one is full.
/// </summary>
public class FlowLayout(int hSpacing = 4, int vSpacing = 4) : ILayoutManager
{
    public int HSpacing { get; } = hSpacing;
    public int VSpacing { get; } = vSpacing;

    /// <summary>
    /// Main flow axis. <see cref="Orientation.Horizontal"/> (default) flows
    /// left-to-right and wraps downward; <see cref="Orientation.Vertical"/>
    /// flows top-to-bottom and wraps to the next column.
    /// </summary>
    public Orientation Orientation { get; set; } = Orientation.Horizontal;

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding) =>
        Orientation == Orientation.Vertical
            ? MeasureVertical(children, available, padding)
            : MeasureHorizontal(children, available, padding);

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        if (Orientation == Orientation.Vertical)
            ArrangeVertical(children, bounds, padding);
        else
            ArrangeHorizontal(children, bounds, padding);
    }

    private Size MeasureHorizontal(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int maxW = available.Width - padding.Horizontal;
        int rowHeight = 0,
            x = 0,
            totalHeight = 0;

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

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

    private void ArrangeHorizontal(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int maxW = bounds.Width - padding.Horizontal;
        int x = 0,
            y = 0,
            rowHeight = 0;

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            var size = child.MeasureOverride(new Size(maxW, int.MaxValue));
            var m = child.Margin;
            int itemW = size.Width + m.Horizontal;

            if (x > 0 && x + itemW > maxW)
            {
                y += rowHeight + VSpacing;
                x = 0;
                rowHeight = 0;
            }

            child.ArrangeOverride(
                new Rectangle(bounds.X + padding.Left + x + m.Left, bounds.Y + padding.Top + y + m.Top, size.Width, size.Height)
            );

            x += itemW + HSpacing;
            rowHeight = Math.Max(rowHeight, size.Height + m.Vertical);
        }
    }

    private Size MeasureVertical(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int maxH = available.Height - padding.Vertical;
        int colWidth = 0,
            y = 0,
            totalWidth = 0;

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            var size = child.MeasureOverride(new Size(int.MaxValue, Math.Max(maxH, 0)));
            var m = child.Margin;
            int itemW = size.Width + m.Horizontal;
            int itemH = size.Height + m.Vertical;

            if (y > 0 && y + itemH > maxH)
            {
                totalWidth += colWidth + HSpacing;
                y = 0;
                colWidth = 0;
            }

            y += itemH + VSpacing;
            colWidth = Math.Max(colWidth, itemW);
        }

        totalWidth += colWidth + padding.Horizontal;
        return new Size(totalWidth, available.Height);
    }

    private void ArrangeVertical(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int maxH = bounds.Height - padding.Vertical;
        int x = 0,
            y = 0,
            colWidth = 0;

        foreach (var child in children)
        {
            if (!child.Visible)
                continue;

            var size = child.MeasureOverride(new Size(int.MaxValue, Math.Max(maxH, 0)));
            var m = child.Margin;
            int itemH = size.Height + m.Vertical;

            if (y > 0 && y + itemH > maxH)
            {
                x += colWidth + HSpacing;
                y = 0;
                colWidth = 0;
            }

            child.ArrangeOverride(
                new Rectangle(bounds.X + padding.Left + x + m.Left, bounds.Y + padding.Top + y + m.Top, size.Width, size.Height)
            );

            y += itemH + VSpacing;
            colWidth = Math.Max(colWidth, size.Width + m.Horizontal);
        }
    }
}

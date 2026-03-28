namespace Darkraise.Win32UI.Layout;

public class StackLayout(Orientation orientation, int spacing = 0) : ILayoutManager
{
    public Orientation Orientation { get; } = orientation;
    public int Spacing { get; } = spacing;

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int totalMain = 0;
        int maxCross = 0;
        int visibleCount = 0;

        // For vertical stacking, children get parent's width but unlimited height
        // For horizontal stacking, children get parent's height but unlimited width
        var childAvailable = Orientation == Orientation.Vertical
            ? new Size(Math.Max(available.Width - padding.Horizontal, 0), int.MaxValue)
            : new Size(int.MaxValue, Math.Max(available.Height - padding.Vertical, 0));

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            visibleCount++;
            var childSize = child.MeasureOverride(childAvailable);
            var m = child.Margin;

            if (Orientation == Orientation.Vertical)
            {
                totalMain += childSize.Height + m.Vertical;
                maxCross = Math.Max(maxCross, childSize.Width + m.Horizontal);
            }
            else
            {
                totalMain += childSize.Width + m.Horizontal;
                maxCross = Math.Max(maxCross, childSize.Height + m.Vertical);
            }
        }

        if (visibleCount > 1)
            totalMain += Spacing * (visibleCount - 1);

        totalMain += Orientation == Orientation.Vertical ? padding.Vertical : padding.Horizontal;
        maxCross += Orientation == Orientation.Vertical ? padding.Horizontal : padding.Vertical;

        return Orientation == Orientation.Vertical
            ? new Size(maxCross, totalMain)
            : new Size(totalMain, maxCross);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        int offset = Orientation == Orientation.Vertical ? padding.Top : padding.Left;
        int crossStart = Orientation == Orientation.Vertical ? padding.Left : padding.Top;
        int crossSize = Orientation == Orientation.Vertical
            ? bounds.Width - padding.Horizontal
            : bounds.Height - padding.Vertical;

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            var m = child.Margin;
            var desired = child.MeasureOverride(new Size(
                Orientation == Orientation.Vertical ? crossSize - m.Horizontal : int.MaxValue,
                Orientation == Orientation.Vertical ? int.MaxValue : crossSize - m.Vertical));

            if (Orientation == Orientation.Vertical)
            {
                offset += m.Top;
                child.ArrangeOverride(new Rectangle(
                    crossStart + m.Left,
                    offset,
                    crossSize - m.Horizontal,
                    desired.Height));
                offset += desired.Height + m.Bottom + Spacing;
            }
            else
            {
                offset += m.Left;
                child.ArrangeOverride(new Rectangle(
                    offset,
                    crossStart + m.Top,
                    desired.Width,
                    crossSize - m.Vertical));
                offset += desired.Width + m.Right + Spacing;
            }
        }
    }
}

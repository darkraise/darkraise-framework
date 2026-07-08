namespace Darkraise.Win32UI.Layout;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Layout for <see cref="ToolBar"/>: a horizontal or vertical stack with fixed spacing and cross-axis
/// centering, where any <see cref="ToolBarSpacer"/> child absorbs the remaining main-axis space (so trailing
/// items pin to the far end). StackLayout has no per-child flex, hence this focused layout rather than a
/// general flex engine.
/// </summary>
internal sealed class ToolBarLayout(Orientation orientation, int spacing) : ILayoutManager
{
    public Orientation Orientation { get; } = orientation;
    public int Spacing { get; } = spacing;

    private static bool IsFlexible(Controls.Control c) => c is ToolBarSpacer;

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        bool horiz = Orientation == Orientation.Horizontal;
        var childAvailable = horiz
            ? new Size(int.MaxValue, System.Math.Max(available.Height - padding.Vertical, 0))
            : new Size(System.Math.Max(available.Width - padding.Horizontal, 0), int.MaxValue);

        int totalMain = 0,
            maxCross = 0,
            visible = 0;
        foreach (var child in children)
        {
            if (!child.Visible)
                continue;
            visible++;
            var s = child.MeasureOverride(childAvailable);
            var m = child.Margin;
            if (horiz)
            {
                totalMain += s.Width + m.Horizontal;
                maxCross = System.Math.Max(maxCross, s.Height + m.Vertical);
            }
            else
            {
                totalMain += s.Height + m.Vertical;
                maxCross = System.Math.Max(maxCross, s.Width + m.Horizontal);
            }
        }
        if (visible > 1)
            totalMain += Spacing * (visible - 1);
        totalMain += horiz ? padding.Horizontal : padding.Vertical;
        maxCross += horiz ? padding.Vertical : padding.Horizontal;
        return horiz ? new Size(totalMain, maxCross) : new Size(maxCross, totalMain);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        bool horiz = Orientation == Orientation.Horizontal;
        int crossStart = horiz ? bounds.Y + padding.Top : bounds.X + padding.Left;
        int crossSize = horiz ? bounds.Height - padding.Vertical : bounds.Width - padding.Horizontal;
        int mainStart = horiz ? bounds.X + padding.Left : bounds.Y + padding.Top;
        int mainTotal = horiz ? bounds.Width - padding.Horizontal : bounds.Height - padding.Vertical;

        // Measure pass: accumulate the fixed main extent and count flexible spacers.
        var measured = new Size[children.Count];
        int visible = 0,
            fixedMain = 0,
            flexCount = 0;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
            {
                measured[i] = default;
                continue;
            }
            visible++;
            var m = child.Margin;
            var avail = horiz
                ? new Size(int.MaxValue, System.Math.Max(crossSize - m.Vertical, 0))
                : new Size(System.Math.Max(crossSize - m.Horizontal, 0), int.MaxValue);
            measured[i] = child.MeasureOverride(avail);
            if (IsFlexible(child))
                flexCount++;
            fixedMain += horiz ? measured[i].Width + m.Horizontal : measured[i].Height + m.Vertical;
        }
        int spacingTotal = visible > 1 ? Spacing * (visible - 1) : 0;
        int free = System.Math.Max(mainTotal - fixedMain - spacingTotal, 0);
        int perFlex = flexCount > 0 ? free / flexCount : 0;

        int offset = mainStart;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
                continue;
            var m = child.Margin;
            var d = measured[i];
            int mainSize = IsFlexible(child) ? perFlex : (horiz ? d.Width : d.Height);

            // Cross-axis: centre each item within the bar's cross extent (never exceeding it).
            int crossExtent = System.Math.Max(crossSize - (horiz ? m.Vertical : m.Horizontal), 0);
            int crossDesired = horiz ? d.Height : d.Width;
            int childCross = System.Math.Min(crossDesired, crossExtent);
            int crossOffset = crossStart + (horiz ? m.Top : m.Left) + (crossExtent - childCross) / 2;

            if (horiz)
            {
                offset += m.Left;
                child.ArrangeOverride(new Rectangle(offset, crossOffset, mainSize, childCross));
                offset += mainSize + m.Right + Spacing;
            }
            else
            {
                offset += m.Top;
                child.ArrangeOverride(new Rectangle(crossOffset, offset, childCross, mainSize));
                offset += mainSize + m.Bottom + Spacing;
            }
        }
    }
}

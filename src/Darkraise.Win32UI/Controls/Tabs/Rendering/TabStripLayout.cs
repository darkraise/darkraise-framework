namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System.Collections.Generic;
using Darkraise.Win32UI.Layout;

public readonly struct TabDragState
{
    public int DraggedIndex { get; init; }
    public int DropTargetIndex { get; init; }
    public int DragGhostOffsetX { get; init; }
    public int DragGhostOffsetY { get; init; }
}

public sealed record TabStripLayoutResult
{
    public IReadOnlyList<Rectangle> TabBounds { get; init; } = [];
    public int TotalContentWidth { get; init; }
    public int OverflowAmount { get; init; }
    public int FirstVisibleIndex { get; init; }
    public int LastVisibleIndex { get; init; }
    public int RowCount { get; init; } = 1;
}

public static class TabStripLayout
{
    public static TabStripLayoutResult ComputeBounds(
        IReadOnlyList<TabItem> tabs,
        TabSizing sizing,
        TabOverflowMode overflow,
        Rectangle stripBounds,
        int scrollOffset,
        TabPosition position,
        Func<int, int> measureWidth,
        TabVariant variant,
        int fixedWidth,
        int minTabWidth,
        int maxTabWidth,
        TabDragState? dragState)
    {
        if (tabs.Count == 0)
            return new TabStripLayoutResult { TabBounds = [], FirstVisibleIndex = -1, LastVisibleIndex = -1 };

        var result = sizing switch
        {
            TabSizing.Auto => LayoutAuto(tabs, stripBounds, scrollOffset, measureWidth),
            TabSizing.Fixed => LayoutFixed(tabs, stripBounds, scrollOffset, fixedWidth),
            TabSizing.Fill => variant == TabVariant.Segmented
                ? LayoutSegmentedMultiRow(tabs, stripBounds, minTabWidth)
                : LayoutFill(tabs, stripBounds),
            TabSizing.AutoWithMinMax => LayoutAutoWithMinMax(tabs, stripBounds, scrollOffset, measureWidth, minTabWidth, maxTabWidth),
            _ => throw new ArgumentOutOfRangeException(nameof(sizing)),
        };

        if (dragState.HasValue)
            result = ApplyDragShift(result, dragState.Value);

        return result;
    }

    private static TabStripLayoutResult ApplyDragShift(TabStripLayoutResult layout, TabDragState drag)
    {
        var bounds = layout.TabBounds.ToArray();
        int from = drag.DraggedIndex;
        int to = drag.DropTargetIndex;
        if (from == to)
        {
            bounds[from] = new Rectangle(
                bounds[from].X + drag.DragGhostOffsetX,
                bounds[from].Y + drag.DragGhostOffsetY,
                bounds[from].Width,
                bounds[from].Height);
            return layout with { TabBounds = bounds };
        }

        int draggedWidth = bounds[from].Width;
        int rangeStart = Math.Min(from, to);
        int rangeEnd = Math.Max(from, to);

        for (int i = rangeStart; i <= rangeEnd; i++)
        {
            if (i == from) continue;
            int shift = from < to ? -draggedWidth : draggedWidth;
            bounds[i] = new Rectangle(
                bounds[i].X + shift,
                bounds[i].Y,
                bounds[i].Width,
                bounds[i].Height);
        }

        int targetX = bounds[from].X;
        if (from < to)
        {
            for (int i = from + 1; i <= to; i++) targetX += bounds[i].Width;
        }
        else
        {
            for (int i = from - 1; i >= to; i--) targetX -= bounds[i].Width;
        }
        bounds[from] = new Rectangle(
            targetX + drag.DragGhostOffsetX,
            bounds[from].Y + drag.DragGhostOffsetY,
            bounds[from].Width,
            bounds[from].Height);

        return layout with { TabBounds = bounds };
    }

    private static TabStripLayoutResult LayoutAuto(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        Func<int, int> measureWidth)
    {
        var bounds = new Rectangle[tabs.Count];
        int x = stripBounds.X - scrollOffset;
        int total = 0;

        for (int i = 0; i < tabs.Count; i++)
        {
            var w = measureWidth(i);
            bounds[i] = new Rectangle(x, stripBounds.Y, w, stripBounds.Height);
            x += w;
            total += w;
        }

        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = Math.Max(0, total - stripBounds.Width),
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
        };
    }

    private static TabStripLayoutResult LayoutFixed(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        int fixedWidth)
    {
        var bounds = new Rectangle[tabs.Count];
        int x = stripBounds.X - scrollOffset;
        int total = fixedWidth * tabs.Count;

        for (int i = 0; i < tabs.Count; i++)
        {
            bounds[i] = new Rectangle(x, stripBounds.Y, fixedWidth, stripBounds.Height);
            x += fixedWidth;
        }

        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = Math.Max(0, total - stripBounds.Width),
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
        };
    }

    private static TabStripLayoutResult LayoutAutoWithMinMax(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        Func<int, int> measureWidth,
        int minTabWidth,
        int maxTabWidth)
    {
        var widths = new int[tabs.Count];
        int total = 0;
        for (int i = 0; i < tabs.Count; i++)
        {
            int w = Math.Clamp(measureWidth(i), minTabWidth, maxTabWidth);
            widths[i] = w;
            total += w;
        }

        int available = stripBounds.Width;
        if (total > available)
        {
            while (total > available)
            {
                int shrinkable = 0;
                for (int i = 0; i < widths.Length; i++)
                    if (widths[i] > minTabWidth) shrinkable++;

                if (shrinkable == 0) break;

                int excess = total - available;
                int perTab = Math.Max(1, excess / shrinkable);
                for (int i = 0; i < widths.Length && total > available; i++)
                {
                    if (widths[i] <= minTabWidth) continue;
                    int reduction = Math.Min(perTab, widths[i] - minTabWidth);
                    widths[i] -= reduction;
                    total -= reduction;
                }
            }
        }

        var bounds = new Rectangle[tabs.Count];
        int x = stripBounds.X - scrollOffset;
        for (int i = 0; i < tabs.Count; i++)
        {
            bounds[i] = new Rectangle(x, stripBounds.Y, widths[i], stripBounds.Height);
            x += widths[i];
        }

        int overflow = Math.Max(0, total - available);
        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = overflow,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
        };
    }

    private static TabStripLayoutResult LayoutFill(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds)
    {
        var bounds = new Rectangle[tabs.Count];
        int baseWidth = stripBounds.Width / tabs.Count;
        int remainder = stripBounds.Width % tabs.Count;
        int x = stripBounds.X;

        for (int i = 0; i < tabs.Count; i++)
        {
            int w = baseWidth + (i < remainder ? 1 : 0);
            bounds[i] = new Rectangle(x, stripBounds.Y, w, stripBounds.Height);
            x += w;
        }

        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = stripBounds.Width,
            OverflowAmount = 0,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
        };
    }

    private static TabStripLayoutResult LayoutSegmentedMultiRow(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int minTabWidth)
    {
        int tabsPerRow = Math.Max(1, stripBounds.Width / minTabWidth);
        if (tabsPerRow >= tabs.Count)
            return LayoutFill(tabs, stripBounds);

        int rowCount = (tabs.Count + tabsPerRow - 1) / tabsPerRow;
        int rowHeight = stripBounds.Height;
        var bounds = new Rectangle[tabs.Count];

        for (int row = 0; row < rowCount; row++)
        {
            int rowStart = row * tabsPerRow;
            int rowEnd = Math.Min(rowStart + tabsPerRow, tabs.Count);
            int rowTabCount = rowEnd - rowStart;
            int baseWidth = stripBounds.Width / rowTabCount;
            int remainder = stripBounds.Width % rowTabCount;

            int x = stripBounds.X;
            int y = stripBounds.Y + row * rowHeight;
            for (int i = rowStart; i < rowEnd; i++)
            {
                int localIndex = i - rowStart;
                int w = baseWidth + (localIndex < remainder ? 1 : 0);
                bounds[i] = new Rectangle(x, y, w, rowHeight);
                x += w;
            }
        }

        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = stripBounds.Width,
            OverflowAmount = 0,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
            RowCount = rowCount,
        };
    }
}

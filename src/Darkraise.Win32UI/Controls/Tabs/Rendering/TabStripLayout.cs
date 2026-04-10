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

        return sizing switch
        {
            TabSizing.Auto => LayoutAuto(tabs, stripBounds, scrollOffset, measureWidth),
            TabSizing.Fixed => LayoutFixed(tabs, stripBounds, scrollOffset, fixedWidth),
            TabSizing.Fill => LayoutFill(tabs, stripBounds),
            _ => throw new NotImplementedException($"Sizing mode {sizing} not yet implemented"),
        };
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
}

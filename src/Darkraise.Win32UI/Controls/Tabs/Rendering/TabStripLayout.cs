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
    public int StripHeight { get; init; }
}

public static class TabStripLayout
{
    // For TabPosition.Left, MinTabWidth/MaxTabWidth are reinterpreted as the min/max tab extent
    // on the scroll axis (height). The semantic — "smallest/largest acceptable tab dimension along
    // the scroll axis" — is identical in both orientations, and these are the only configuration
    // values available on the control. Likewise, measureWidth returns the tab's extent on the
    // scroll axis (width in horizontal mode, height in vertical mode).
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
        TabDragState? dragState,
        int singleRowHeight = 0,
        int activeIndex = -1,
        bool fillStopsAtMinimum = false,
        Func<int, int>? minExtent = null
    )
    {
        if (tabs.Count == 0)
            return new TabStripLayoutResult
            {
                TabBounds = [],
                FirstVisibleIndex = -1,
                LastVisibleIndex = -1,
                StripHeight = stripBounds.Height,
            };

        // Segmented variant always renders with Fill layout regardless of the requested sizing.
        // Gated on Top because Segmented does not support Left; TabControl falls back to Elevated
        // in that case, but TabStripLayout should stay well-behaved if called directly.
        if (variant == TabVariant.Segmented && position == TabPosition.Top)
            sizing = TabSizing.Fill;

        bool isVertical = position == TabPosition.Left;

        var result = sizing switch
        {
            TabSizing.Auto => LayoutAuto(tabs, stripBounds, scrollOffset, measureWidth, isVertical),
            TabSizing.Fixed => LayoutFixed(tabs, stripBounds, scrollOffset, fixedWidth, isVertical),
            TabSizing.Fill => variant == TabVariant.Segmented && !isVertical
                ? LayoutSegmentedMultiRow(
                    tabs,
                    stripBounds,
                    minTabWidth,
                    singleRowHeight > 0 ? singleRowHeight : stripBounds.Height
                )
                : LayoutFill(tabs, stripBounds, isVertical, fillStopsAtMinimum ? minTabWidth : 0, overflow, activeIndex),
            TabSizing.AutoWithMinMax => isVertical
                // Min/MaxTabWidth are WIDTH constraints; for a vertical (Left) strip the along-axis is
                // height, so clamping to them would force every tab to MinTabWidth tall. Stack at the
                // natural measured height instead.
                ? LayoutAuto(tabs, stripBounds, scrollOffset, measureWidth, isVertical)
                : LayoutAutoWithMinMax(
                    tabs,
                    stripBounds,
                    scrollOffset,
                    measureWidth,
                    minTabWidth,
                    maxTabWidth,
                    isVertical,
                    minExtent
                ),
            _ => throw new ArgumentOutOfRangeException(nameof(sizing)),
        };

        if (dragState.HasValue)
            result = ApplyDragShift(result, dragState.Value, stripBounds, isVertical);
        else if (overflow == TabOverflowMode.Scroll)
            result = WholeTabsOnly(result, stripBounds, isVertical, trailingReserve: 0);
        // Fill lays out its own menu row, clear of the chevron and with the active tab out of order.
        else if (overflow == TabOverflowMode.Menu && sizing != TabSizing.Fill)
            result = WholeTabsOnly(result, stripBounds, isVertical, Input.TabOverflowController.ChevronSize);

        return result;
    }

    // A scrolled strip draws only the tabs that fit whole: a tab cut at either edge reads as a different, shorter
    // label. When no tab fits whole (one tab wider than the strip), the range stays as laid out and the clip cuts it.
    // A menu strip's chevron paints over its trailing edge, so a tab under it is cut too.
    private static TabStripLayoutResult WholeTabsOnly(
        TabStripLayoutResult layout,
        Rectangle stripBounds,
        bool isVertical,
        int trailingReserve
    )
    {
        if (layout.OverflowAmount <= 0)
            return layout;
        int start = isVertical ? stripBounds.Y : stripBounds.X;
        int end = start + (isVertical ? stripBounds.Height : stripBounds.Width) - trailingReserve;
        int first = -1;
        int last = -1;
        for (int i = 0; i < layout.TabBounds.Count; i++)
        {
            var b = layout.TabBounds[i];
            int tabStart = isVertical ? b.Y : b.X;
            int tabEnd = tabStart + (isVertical ? b.Height : b.Width);
            if (tabStart < start || tabEnd > end)
                continue;
            if (first < 0)
                first = i;
            last = i;
        }
        return first < 0 ? layout : layout with { FirstVisibleIndex = first, LastVisibleIndex = last };
    }

    // DropTargetIndex is the dragged tab's index AFTER the move. The tabs it passes close the gap it
    // left, and the dragged tab itself tracks the pointer along the strip only, kept inside the strip.
    private static TabStripLayoutResult ApplyDragShift(
        TabStripLayoutResult layout,
        TabDragState drag,
        Rectangle stripBounds,
        bool isVertical
    )
    {
        var bounds = layout.TabBounds.ToArray();
        int from = drag.DraggedIndex;
        int to = drag.DropTargetIndex;
        // The drag snapshot can outlive a tab removed mid-drag; drawing the plain layout beats throwing from paint.
        if (from < 0 || from >= bounds.Length || to < 0 || to >= bounds.Length)
            return layout;

        var dragged = bounds[from];
        int extent = isVertical ? dragged.Height : dragged.Width;

        int shift = from < to ? -extent : extent;
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++)
        {
            if (i != from)
                bounds[i] = isVertical ? bounds[i] with { Y = bounds[i].Y + shift } : bounds[i] with { X = bounds[i].X + shift };
        }

        int stripStart = isVertical ? stripBounds.Y : stripBounds.X;
        int stripEnd = stripStart + (isVertical ? stripBounds.Height : stripBounds.Width);
        int along = isVertical ? dragged.Y + drag.DragGhostOffsetY : dragged.X + drag.DragGhostOffsetX;
        along = Math.Max(stripStart, Math.Min(along, stripEnd - extent));
        bounds[from] = isVertical ? dragged with { Y = along } : dragged with { X = along };

        return layout with
        {
            TabBounds = bounds,
        };
    }

    private static Rectangle MakeTab(int along, int crossStart, int extent, int crossExtent, bool isVertical) =>
        isVertical
            ? new Rectangle(crossStart, along, crossExtent, extent)
            : new Rectangle(along, crossStart, extent, crossExtent);

    private static TabStripLayoutResult LayoutAuto(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        Func<int, int> measureWidth,
        bool isVertical
    )
    {
        var bounds = new Rectangle[tabs.Count];
        int along = (isVertical ? stripBounds.Y : stripBounds.X) - scrollOffset;
        int crossStart = isVertical ? stripBounds.X : stripBounds.Y;
        int crossExtent = isVertical ? stripBounds.Width : stripBounds.Height;
        int total = 0;

        for (int i = 0; i < tabs.Count; i++)
        {
            var extent = measureWidth(i);
            bounds[i] = MakeTab(along, crossStart, extent, crossExtent, isVertical);
            along += extent;
            total += extent;
        }

        int available = isVertical ? stripBounds.Height : stripBounds.Width;
        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = Math.Max(0, total - available),
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
            StripHeight = stripBounds.Height,
        };
    }

    private static TabStripLayoutResult LayoutFixed(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        int fixedWidth,
        bool isVertical
    )
    {
        var bounds = new Rectangle[tabs.Count];
        int along = (isVertical ? stripBounds.Y : stripBounds.X) - scrollOffset;
        int crossStart = isVertical ? stripBounds.X : stripBounds.Y;
        int crossExtent = isVertical ? stripBounds.Width : stripBounds.Height;
        int total = fixedWidth * tabs.Count;

        for (int i = 0; i < tabs.Count; i++)
        {
            bounds[i] = MakeTab(along, crossStart, fixedWidth, crossExtent, isVertical);
            along += fixedWidth;
        }

        int available = isVertical ? stripBounds.Height : stripBounds.Width;
        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = Math.Max(0, total - available),
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
            StripHeight = stripBounds.Height,
        };
    }

    private static TabStripLayoutResult LayoutAutoWithMinMax(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int scrollOffset,
        Func<int, int> measureWidth,
        int minTabWidth,
        int maxTabWidth,
        bool isVertical,
        Func<int, int>? minExtent
    )
    {
        // MinTabWidth/MaxTabWidth are ungated public setters; normalise so Math.Clamp can't throw
        // (min > max) from the paint path, which has no surrounding try/catch and would crash the window.
        minTabWidth = Math.Max(0, minTabWidth);
        maxTabWidth = Math.Max(minTabWidth, maxTabWidth);

        var widths = new int[tabs.Count];
        var floors = new int[tabs.Count];
        int total = 0;
        for (int i = 0; i < tabs.Count; i++)
        {
            floors[i] = Math.Max(minTabWidth, minExtent?.Invoke(i) ?? 0);
            int w = Math.Max(Math.Clamp(measureWidth(i), minTabWidth, maxTabWidth), floors[i]);
            widths[i] = w;
            total += w;
        }

        int available = isVertical ? stripBounds.Height : stripBounds.Width;
        if (total > available)
        {
            while (total > available)
            {
                int shrinkable = 0;
                for (int i = 0; i < widths.Length; i++)
                    if (widths[i] > floors[i])
                        shrinkable++;

                if (shrinkable == 0)
                    break;

                int excess = total - available;
                int perTab = Math.Max(1, excess / shrinkable);
                for (int i = 0; i < widths.Length && total > available; i++)
                {
                    if (widths[i] <= floors[i])
                        continue;
                    int reduction = Math.Min(perTab, widths[i] - floors[i]);
                    widths[i] -= reduction;
                    total -= reduction;
                }
            }
        }

        var bounds = new Rectangle[tabs.Count];
        int along = (isVertical ? stripBounds.Y : stripBounds.X) - scrollOffset;
        int crossStart = isVertical ? stripBounds.X : stripBounds.Y;
        int crossExtent = isVertical ? stripBounds.Width : stripBounds.Height;

        for (int i = 0; i < tabs.Count; i++)
        {
            bounds[i] = MakeTab(along, crossStart, widths[i], crossExtent, isVertical);
            along += widths[i];
        }

        int overflow = Math.Max(0, total - available);
        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = total,
            OverflowAmount = overflow,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
            StripHeight = stripBounds.Height,
        };
    }

    private static TabStripLayoutResult LayoutFill(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        bool isVertical,
        int minTabWidth = 0,
        TabOverflowMode overflow = TabOverflowMode.Scroll,
        int activeIndex = -1
    )
    {
        var bounds = new Rectangle[tabs.Count];
        int available = isVertical ? stripBounds.Height : stripBounds.Width;

        // Opted in (a minimum above 0) under a menu overflow, a shared row stops shrinking at the minimum width:
        // the tabs past the strip overflow into the menu instead of every tab narrowing past legibility.
        // MinTabWidth is a width, so only a horizontal strip takes it; Scroll keeps the unbounded shrink.
        if (!isVertical && overflow == TabOverflowMode.Menu && minTabWidth > 0 && available / tabs.Count < minTabWidth)
        {
            // The menu chevron paints over the strip's trailing edge instead of taking layout space, so the tabs
            // that show share the room left of it and the rest start past the strip, where none of them is drawn
            // under the chevron. Fill never scrolls, so the overflowed tabs never slide back into view.
            int room = Math.Max(0, available - Input.TabOverflowController.ChevronSize);
            int shown = Math.Max(1, room / minTabWidth);
            // An active tab past the shown ones takes the last slot, so the row always shows which tab is active;
            // the tab it displaces joins the overflow.
            bool activeOverflows = activeIndex >= shown && activeIndex < tabs.Count;
            int x = stripBounds.X;
            int slot = 0;
            int past = 0;
            for (int i = 0; i < tabs.Count; i++)
            {
                bool inRow = activeOverflows ? i < shown - 1 || i == activeIndex : i < shown;
                if (inRow)
                {
                    int width = room / shown + (slot < room % shown ? 1 : 0);
                    bounds[i] = new Rectangle(x, stripBounds.Y, width, stripBounds.Height);
                    x += width;
                    slot++;
                }
                else
                {
                    bounds[i] = new Rectangle(
                        stripBounds.X + available + past * minTabWidth,
                        stripBounds.Y,
                        minTabWidth,
                        stripBounds.Height
                    );
                    past++;
                }
            }
            int total = available + (tabs.Count - shown) * minTabWidth;
            return new TabStripLayoutResult
            {
                TabBounds = bounds,
                TotalContentWidth = total,
                OverflowAmount = total - available,
                FirstVisibleIndex = 0,
                LastVisibleIndex = tabs.Count - 1,
                StripHeight = stripBounds.Height,
            };
        }

        int baseExtent = available / tabs.Count;
        int remainder = available % tabs.Count;

        int along = isVertical ? stripBounds.Y : stripBounds.X;
        int crossStart = isVertical ? stripBounds.X : stripBounds.Y;
        int crossExtent = isVertical ? stripBounds.Width : stripBounds.Height;

        for (int i = 0; i < tabs.Count; i++)
        {
            int extent = baseExtent + (i < remainder ? 1 : 0);
            bounds[i] = MakeTab(along, crossStart, extent, crossExtent, isVertical);
            along += extent;
        }

        return new TabStripLayoutResult
        {
            TabBounds = bounds,
            TotalContentWidth = available,
            OverflowAmount = 0,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabs.Count - 1,
            StripHeight = stripBounds.Height,
        };
    }

    private static TabStripLayoutResult LayoutSegmentedMultiRow(
        IReadOnlyList<TabItem> tabs,
        Rectangle stripBounds,
        int minTabWidth,
        int singleRowHeight
    )
    {
        int tabsPerRow = Math.Max(1, stripBounds.Width / Math.Max(1, minTabWidth));
        if (tabsPerRow >= tabs.Count)
            return LayoutFill(tabs, stripBounds, isVertical: false);

        int rowCount = (tabs.Count + tabsPerRow - 1) / tabsPerRow;
        int rowHeight = singleRowHeight;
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
            StripHeight = rowCount * rowHeight,
        };
    }
}

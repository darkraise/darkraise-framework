namespace Darkraise.Win32UI.Controls.Tabs.Input;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal enum ChevronZone
{
    None,
    Back,
    Forward,
    Menu,
}

internal sealed class TabOverflowController
{
    public const int ChevronSize = 24;

    private int _scrollOffset;
    private int _overflowAmount;
    private int _stripWidth;
    private const int WheelStep = 60;

    public ChevronZone HoverZone { get; set; }
    public ChevronZone PressedZone { get; set; }

    public int ScrollOffset => _scrollOffset;

    public int OverflowAmount => _overflowAmount;

    public void Configure(int overflowAmount, int stripWidth, TabOverflowMode overflow = TabOverflowMode.Scroll)
    {
        _overflowAmount = Math.Max(0, overflowAmount);
        _stripWidth = stripWidth;
        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScrollOffset(overflow));
    }

    public void HandleWheel(int delta)
    {
        int step = delta > 0 ? -WheelStep : +WheelStep;
        _scrollOffset = Math.Clamp(_scrollOffset + step, 0, _overflowAmount);
    }

    /// <summary>
    /// Scrolls by one whole tab: forward to the next tab's start, back to the previous one's, so the strip's
    /// leading edge lands on a tab boundary. <paramref name="tabBounds"/> is the last layout, laid out from the
    /// current offset, with tab 0 at the start of the content.
    /// </summary>
    public void StepByTab(bool forward, IReadOnlyList<Rectangle> tabBounds, bool isVertical)
    {
        if (tabBounds.Count == 0)
            return;
        int origin = isVertical ? tabBounds[0].Y : tabBounds[0].X;
        int target = forward ? _overflowAmount : 0;
        for (int i = 0; i < tabBounds.Count; i++)
        {
            int start = (isVertical ? tabBounds[i].Y : tabBounds[i].X) - origin;
            if (forward && start > _scrollOffset)
            {
                target = start;
                break;
            }
            if (!forward && start < _scrollOffset)
                target = start;
        }
        _scrollOffset = Math.Clamp(target, 0, _overflowAmount);
    }

    // Menu mode paints a single trailing chevron over the strip's content instead of reserving
    // space for it in layout (TabStripLayout measures tabs against the full strip width). Scrolling
    // past the raw content overflow by one chevron width lets the last tab clear that trailing zone
    // instead of always landing flush with the strip edge — but only when there is real overflow to
    // begin with, otherwise a tab sitting near the edge of a fully-fitting strip would be scrolled
    // for a chevron that will never be painted (PaintMenuChevron is gated on hidden tabs existing).
    // A menu strip also scrolls past that, up to its whole content, so its leading edge can land on a tab's start
    // (TabControl snaps it there; a menu strip has no wheel or chevron scrolling of its own).
    private int MaxScrollOffset(TabOverflowMode overflow) =>
        overflow == TabOverflowMode.Menu && _overflowAmount > 0 ? _overflowAmount + _stripWidth : _overflowAmount;

    public void ScrollTo(int offset, TabOverflowMode overflow) =>
        _scrollOffset = Math.Clamp(offset, 0, MaxScrollOffset(overflow));

    /// <summary>
    /// Adjust the scroll offset so the given along-axis range is visible.
    /// Caller passes the strip's along-axis start/size and the tab's along-axis position/size —
    /// for a Top strip that's X/Width, for a Left strip it's Y/Height.
    /// </summary>
    public void ScrollIntoView(
        int tabAlongPos,
        int tabAlongSize,
        int stripAlongStart,
        int stripAlongSize,
        TabOverflowMode overflow = TabOverflowMode.Scroll
    )
    {
        // Menu mode reserves the trailing chevron gutter from the visible window so the revealed
        // tab's close button doesn't end up underneath the chevron; see MaxScrollOffset.
        int effectiveStripAlongSize =
            overflow == TabOverflowMode.Menu && _overflowAmount > 0 ? Math.Max(0, stripAlongSize - ChevronSize) : stripAlongSize;

        // tabAlongPos is in layout space (already offset by -_scrollOffset); add it back to get raw position.
        int rawStart = tabAlongPos + _scrollOffset;
        int rawEnd = rawStart + tabAlongSize;

        int visibleStart = stripAlongStart + _scrollOffset;
        int visibleEnd = stripAlongStart + _scrollOffset + effectiveStripAlongSize;

        if (rawStart < visibleStart)
            _scrollOffset = Math.Max(0, rawStart - stripAlongStart);
        else if (rawEnd > visibleEnd)
            _scrollOffset = Math.Clamp(rawEnd - stripAlongStart - effectiveStripAlongSize, 0, MaxScrollOffset(overflow));
    }

    // Retained rectangle-shaped overload for existing tests that predate the along-axis API.
    public void ScrollIntoView(Rectangle tabBounds, int stripLeft, int stripWidth) =>
        ScrollIntoView(tabBounds.X, tabBounds.Width, stripLeft, stripWidth);

    /// <summary>
    /// Indices of tabs scrolled out of the visible along-axis range. Caller passes the strip's
    /// along-axis start/size — X/Width for a Top strip, Y/Height for a Left strip (isVertical).
    /// </summary>
    public static IReadOnlyList<int> GetHiddenTabIndices(
        IReadOnlyList<Rectangle> tabBounds,
        int stripAlongStart,
        int stripAlongSize,
        bool isVertical
    )
    {
        var hidden = new List<int>();
        int visibleStart = stripAlongStart;
        int visibleEnd = stripAlongStart + stripAlongSize;

        for (int i = 0; i < tabBounds.Count; i++)
        {
            var b = tabBounds[i];
            int start = isVertical ? b.Y : b.X;
            int size = isVertical ? b.Height : b.Width;
            if (start + size <= visibleStart || start >= visibleEnd)
                hidden.Add(i);
        }
        return hidden;
    }

    // Retained X-axis overload for existing callers/tests that predate the along-axis API.
    public static IReadOnlyList<int> GetHiddenTabIndices(IReadOnlyList<Rectangle> tabBounds, int stripLeft, int stripWidth) =>
        GetHiddenTabIndices(tabBounds, stripLeft, stripWidth, isVertical: false);

    public bool CanScrollBack => _scrollOffset > 0;
    public bool CanScrollForward => _scrollOffset < _overflowAmount;

    public ChevronZone HitTestChevron(int x, int y, Rectangle stripBounds, TabPosition position, TabOverflowMode mode)
    {
        if (_overflowAmount <= 0)
            return ChevronZone.None;

        if (mode == TabOverflowMode.Scroll)
        {
            if (CanScrollBack)
            {
                var back = GetScrollBackRect(stripBounds, position);
                if (x >= back.X && x < back.X + back.Width && y >= back.Y && y < back.Y + back.Height)
                    return ChevronZone.Back;
            }
            if (CanScrollForward)
            {
                var fwd = GetScrollForwardRect(stripBounds, position);
                if (x >= fwd.X && x < fwd.X + fwd.Width && y >= fwd.Y && y < fwd.Y + fwd.Height)
                    return ChevronZone.Forward;
            }
        }
        else if (mode == TabOverflowMode.Menu)
        {
            var r = GetMenuChevronRect(stripBounds, position);
            if (x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height)
                return ChevronZone.Menu;
        }
        return ChevronZone.None;
    }

    private static Rectangle GetScrollBackRect(Rectangle stripBounds, TabPosition position) =>
        position == TabPosition.Top
            ? new Rectangle(stripBounds.X, stripBounds.Y, ChevronSize, stripBounds.Height)
            : new Rectangle(stripBounds.X, stripBounds.Y, stripBounds.Width, ChevronSize);

    private static Rectangle GetScrollForwardRect(Rectangle stripBounds, TabPosition position) =>
        position == TabPosition.Top
            ? new Rectangle(stripBounds.X + stripBounds.Width - ChevronSize, stripBounds.Y, ChevronSize, stripBounds.Height)
            : new Rectangle(stripBounds.X, stripBounds.Y + stripBounds.Height - ChevronSize, stripBounds.Width, ChevronSize);

    private enum InnerEdge
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    // A scroll button is a raised surface (distinct from the strip/tabs) with a divider on the edge that
    // faces the scrolling tabs, so it reads as a separate control rather than part of the tab row.
    private void PaintScrollButton(IDrawingContext ctx, Rectangle rect, ChevronZone zone, ThemeTokens tokens, InnerEdge inner)
    {
        var bg =
            PressedZone == zone ? tokens.Surface3
            : HoverZone == zone ? tokens.Surface2
            : tokens.SurfaceBase;
        ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);

        int r = rect.X + rect.Width;
        int b = rect.Y + rect.Height;
        switch (inner)
        {
            case InnerEdge.Right:
                ctx.DrawLine(r, rect.Y, r, b, tokens.Border);
                break;
            case InnerEdge.Left:
                ctx.DrawLine(rect.X, rect.Y, rect.X, b, tokens.Border);
                break;
            case InnerEdge.Bottom:
                ctx.DrawLine(rect.X, b, r, b, tokens.Border);
                break;
            case InnerEdge.Top:
                ctx.DrawLine(rect.X, rect.Y, r, rect.Y, tokens.Border);
                break;
        }
    }

    public void PaintChevrons(IDrawingContext ctx, Rectangle stripBounds, TabPosition position, ThemeTokens tokens)
    {
        if (_overflowAmount == 0)
            return;

        var fg = tokens.Foreground;

        if (position == TabPosition.Top)
        {
            int cy = stripBounds.Y + stripBounds.Height / 2;

            if (CanScrollBack)
            {
                var rect = GetScrollBackRect(stripBounds, position);
                PaintScrollButton(ctx, rect, ChevronZone.Back, tokens, InnerEdge.Right);
                DrawLeftChevron(ctx, rect.X + rect.Width / 2, cy, fg);
            }

            if (CanScrollForward)
            {
                var rect = GetScrollForwardRect(stripBounds, position);
                PaintScrollButton(ctx, rect, ChevronZone.Forward, tokens, InnerEdge.Left);
                DrawRightChevron(ctx, rect.X + rect.Width / 2, cy, fg);
            }
        }
        else
        {
            int cx = stripBounds.X + stripBounds.Width / 2;

            if (CanScrollBack)
            {
                var rect = GetScrollBackRect(stripBounds, position);
                PaintScrollButton(ctx, rect, ChevronZone.Back, tokens, InnerEdge.Bottom);
                DrawUpChevron(ctx, cx, rect.Y + rect.Height / 2, fg);
            }

            if (CanScrollForward)
            {
                var rect = GetScrollForwardRect(stripBounds, position);
                PaintScrollButton(ctx, rect, ChevronZone.Forward, tokens, InnerEdge.Top);
                DrawDownChevron(ctx, cx, rect.Y + rect.Height / 2, fg);
            }
        }
    }

    /// <summary>
    /// Paint a single trailing chevron in Menu overflow mode — right end of a Top strip or bottom of a Left strip.
    /// </summary>
    public void PaintMenuChevron(IDrawingContext ctx, Rectangle stripBounds, TabPosition position, ThemeTokens tokens)
    {
        var rect = GetMenuChevronRect(stripBounds, position);
        var inner = position == TabPosition.Top ? InnerEdge.Left : InnerEdge.Top;
        PaintScrollButton(ctx, rect, ChevronZone.Menu, tokens, inner);
        DrawDownChevron(ctx, rect.X + rect.Width / 2, rect.Y + rect.Height / 2, tokens.Foreground);
    }

    public static Rectangle GetMenuChevronRect(Rectangle stripBounds, TabPosition position) =>
        position == TabPosition.Top
            ? new Rectangle(stripBounds.X + stripBounds.Width - ChevronSize, stripBounds.Y, ChevronSize, stripBounds.Height)
            : new Rectangle(stripBounds.X, stripBounds.Y + stripBounds.Height - ChevronSize, stripBounds.Width, ChevronSize);

    public static bool IsMenuChevronHit(int x, int y, Rectangle stripBounds, TabPosition position)
    {
        var r = GetMenuChevronRect(stripBounds, position);
        return x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
    }

    private static void DrawLeftChevron(IDrawingContext ctx, int cx, int cy, Color color)
    {
        const int s = 5;
        ctx.DrawLine(cx + s / 2f, cy - s, cx - s / 2f, cy, color, thickness: 2f);
        ctx.DrawLine(cx - s / 2f, cy, cx + s / 2f, cy + s, color, thickness: 2f);
    }

    private static void DrawRightChevron(IDrawingContext ctx, int cx, int cy, Color color)
    {
        const int s = 5;
        ctx.DrawLine(cx - s / 2f, cy - s, cx + s / 2f, cy, color, thickness: 2f);
        ctx.DrawLine(cx + s / 2f, cy, cx - s / 2f, cy + s, color, thickness: 2f);
    }

    private static void DrawUpChevron(IDrawingContext ctx, int cx, int cy, Color color)
    {
        const int s = 5;
        ctx.DrawLine(cx - s, cy + s / 2f, cx, cy - s / 2f, color, thickness: 2f);
        ctx.DrawLine(cx, cy - s / 2f, cx + s, cy + s / 2f, color, thickness: 2f);
    }

    private static void DrawDownChevron(IDrawingContext ctx, int cx, int cy, Color color)
    {
        const int s = 5;
        ctx.DrawLine(cx - s, cy - s / 2f, cx, cy + s / 2f, color, thickness: 2f);
        ctx.DrawLine(cx, cy + s / 2f, cx + s, cy - s / 2f, color, thickness: 2f);
    }
}

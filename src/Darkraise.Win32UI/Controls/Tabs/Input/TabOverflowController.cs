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

    public void Configure(int overflowAmount, int stripWidth)
    {
        _overflowAmount = Math.Max(0, overflowAmount);
        _stripWidth = stripWidth;
        _scrollOffset = Math.Clamp(_scrollOffset, 0, _overflowAmount);
    }

    public void HandleWheel(int delta)
    {
        int step = delta > 0 ? -WheelStep : +WheelStep;
        _scrollOffset = Math.Clamp(_scrollOffset + step, 0, _overflowAmount);
    }

    /// <summary>
    /// Adjust the scroll offset so the given along-axis range is visible.
    /// Caller passes the strip's along-axis start/size and the tab's along-axis position/size —
    /// for a Top strip that's X/Width, for a Left strip it's Y/Height.
    /// </summary>
    public void ScrollIntoView(int tabAlongPos, int tabAlongSize, int stripAlongStart, int stripAlongSize)
    {
        // tabAlongPos is in layout space (already offset by -_scrollOffset); add it back to get raw position.
        int rawStart = tabAlongPos + _scrollOffset;
        int rawEnd = rawStart + tabAlongSize;

        int visibleStart = stripAlongStart + _scrollOffset;
        int visibleEnd = stripAlongStart + _scrollOffset + stripAlongSize;

        if (rawStart < visibleStart)
            _scrollOffset = Math.Max(0, rawStart - stripAlongStart);
        else if (rawEnd > visibleEnd)
            _scrollOffset = Math.Clamp(rawEnd - stripAlongStart - stripAlongSize, 0, _overflowAmount);
    }

    // Retained rectangle-shaped overload for existing tests that predate the along-axis API.
    public void ScrollIntoView(Rectangle tabBounds, int stripLeft, int stripWidth) =>
        ScrollIntoView(tabBounds.X, tabBounds.Width, stripLeft, stripWidth);

    /// <summary>
    /// Indices of tabs scrolled out of the visible along-axis range. Caller passes the strip's
    /// along-axis start/size — X/Width for a Top strip, Y/Height for a Left strip (isVertical).
    /// </summary>
    public IReadOnlyList<int> GetHiddenTabIndices(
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
    public IReadOnlyList<int> GetHiddenTabIndices(IReadOnlyList<Rectangle> tabBounds, int stripLeft, int stripWidth) =>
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

    public void PaintChevrons(IDrawingContext ctx, Rectangle stripBounds, TabPosition position, ThemeTokens tokens)
    {
        if (_overflowAmount == 0)
            return;

        if (position == TabPosition.Top)
        {
            int cy = stripBounds.Y + stripBounds.Height / 2;

            if (CanScrollBack)
            {
                var rect = GetScrollBackRect(stripBounds, position);
                var bg =
                    PressedZone == ChevronZone.Back ? tokens.Surface3
                    : HoverZone == ChevronZone.Back ? tokens.Surface2
                    : tokens.Background;
                var fg = HoverZone == ChevronZone.Back ? tokens.Foreground : tokens.ForegroundMuted;
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);
                DrawLeftChevron(ctx, rect.X + rect.Width / 2, cy, fg);
            }

            if (CanScrollForward)
            {
                var rect = GetScrollForwardRect(stripBounds, position);
                var bg =
                    PressedZone == ChevronZone.Forward ? tokens.Surface3
                    : HoverZone == ChevronZone.Forward ? tokens.Surface2
                    : tokens.Background;
                var fg = HoverZone == ChevronZone.Forward ? tokens.Foreground : tokens.ForegroundMuted;
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);
                DrawRightChevron(ctx, rect.X + rect.Width / 2, cy, fg);
            }
        }
        else
        {
            int cx = stripBounds.X + stripBounds.Width / 2;

            if (CanScrollBack)
            {
                var rect = GetScrollBackRect(stripBounds, position);
                var bg =
                    PressedZone == ChevronZone.Back ? tokens.Surface3
                    : HoverZone == ChevronZone.Back ? tokens.Surface2
                    : tokens.Background;
                var fg = HoverZone == ChevronZone.Back ? tokens.Foreground : tokens.ForegroundMuted;
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);
                DrawUpChevron(ctx, cx, rect.Y + rect.Height / 2, fg);
            }

            if (CanScrollForward)
            {
                var rect = GetScrollForwardRect(stripBounds, position);
                var bg =
                    PressedZone == ChevronZone.Forward ? tokens.Surface3
                    : HoverZone == ChevronZone.Forward ? tokens.Surface2
                    : tokens.Background;
                var fg = HoverZone == ChevronZone.Forward ? tokens.Foreground : tokens.ForegroundMuted;
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);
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
        var bg =
            PressedZone == ChevronZone.Menu ? tokens.Surface3
            : HoverZone == ChevronZone.Menu ? tokens.Surface2
            : tokens.Background;
        var fg = HoverZone == ChevronZone.Menu ? tokens.Foreground : tokens.ForegroundMuted;
        ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, bg);

        int cx = rect.X + rect.Width / 2;
        int cy = rect.Y + rect.Height / 2;
        DrawDownChevron(ctx, cx, cy, fg);
    }

    public Rectangle GetMenuChevronRect(Rectangle stripBounds, TabPosition position) =>
        position == TabPosition.Top
            ? new Rectangle(stripBounds.X + stripBounds.Width - ChevronSize, stripBounds.Y, ChevronSize, stripBounds.Height)
            : new Rectangle(stripBounds.X, stripBounds.Y + stripBounds.Height - ChevronSize, stripBounds.Width, ChevronSize);

    public bool IsMenuChevronHit(int x, int y, Rectangle stripBounds, TabPosition position)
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

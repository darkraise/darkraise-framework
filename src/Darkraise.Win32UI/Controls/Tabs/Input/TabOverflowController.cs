namespace Darkraise.Win32UI.Controls.Tabs.Input;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal sealed class TabOverflowController
{
    public const int ChevronSize = 24;

    private int _scrollOffset;
    private int _overflowAmount;
    private int _stripWidth;
    private const int WheelStep = 60;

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
    public void ScrollIntoView(Rectangle tabBounds, int stripLeft, int stripWidth)
        => ScrollIntoView(tabBounds.X, tabBounds.Width, stripLeft, stripWidth);

    public IReadOnlyList<int> GetHiddenTabIndices(IReadOnlyList<Rectangle> tabBounds, int stripLeft, int stripWidth)
    {
        var hidden = new List<int>();
        int visibleLeft = stripLeft;
        int visibleRight = stripLeft + stripWidth;

        for (int i = 0; i < tabBounds.Count; i++)
        {
            var b = tabBounds[i];
            if (b.X + b.Width <= visibleLeft || b.X >= visibleRight)
                hidden.Add(i);
        }
        return hidden;
    }

    public bool CanScrollBack => _scrollOffset > 0;
    public bool CanScrollForward => _scrollOffset < _overflowAmount;

    public void PaintChevrons(IDrawingContext ctx, Rectangle stripBounds, TabPosition position, ThemeTokens tokens)
    {
        if (_overflowAmount == 0) return;

        if (position == TabPosition.Top)
        {
            int cy = stripBounds.Y + stripBounds.Height / 2;

            if (CanScrollBack)
            {
                var rect = new Rectangle(stripBounds.X, stripBounds.Y, ChevronSize, stripBounds.Height);
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
                DrawLeftChevron(ctx, rect.X + rect.Width / 2, cy, tokens.ForegroundMuted);
            }

            if (CanScrollForward)
            {
                var rect = new Rectangle(stripBounds.X + stripBounds.Width - ChevronSize, stripBounds.Y, ChevronSize, stripBounds.Height);
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
                DrawRightChevron(ctx, rect.X + rect.Width / 2, cy, tokens.ForegroundMuted);
            }
        }
        else // Left position — chevrons are top/bottom
        {
            int cx = stripBounds.X + stripBounds.Width / 2;

            if (CanScrollBack)
            {
                var rect = new Rectangle(stripBounds.X, stripBounds.Y, stripBounds.Width, ChevronSize);
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
                DrawUpChevron(ctx, cx, rect.Y + rect.Height / 2, tokens.ForegroundMuted);
            }

            if (CanScrollForward)
            {
                var rect = new Rectangle(stripBounds.X, stripBounds.Y + stripBounds.Height - ChevronSize, stripBounds.Width, ChevronSize);
                ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
                DrawDownChevron(ctx, cx, rect.Y + rect.Height / 2, tokens.ForegroundMuted);
            }
        }
    }

    /// <summary>
    /// Paint a single trailing chevron in Menu overflow mode — right end of a Top strip or bottom of a Left strip.
    /// </summary>
    public void PaintMenuChevron(IDrawingContext ctx, Rectangle stripBounds, TabPosition position, ThemeTokens tokens)
    {
        if (position == TabPosition.Top)
        {
            var rect = new Rectangle(stripBounds.X + stripBounds.Width - ChevronSize, stripBounds.Y, ChevronSize, stripBounds.Height);
            ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
            DrawDownChevron(ctx, rect.X + rect.Width / 2, stripBounds.Y + stripBounds.Height / 2, tokens.ForegroundMuted);
        }
        else
        {
            var rect = new Rectangle(stripBounds.X, stripBounds.Y + stripBounds.Height - ChevronSize, stripBounds.Width, ChevronSize);
            ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, tokens.Background);
            DrawDownChevron(ctx, stripBounds.X + stripBounds.Width / 2, rect.Y + rect.Height / 2, tokens.ForegroundMuted);
        }
    }

    public Rectangle GetMenuChevronRect(Rectangle stripBounds, TabPosition position)
        => position == TabPosition.Top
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

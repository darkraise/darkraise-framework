namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class UnderlineTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) =>
        new(horizontal: 12, vertical: 10);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc)
    {
        var (textWidth, textHeight) = mc.Renderer.MeasureText(
            ctx, item.Header, mc.Tokens.FontSizeMd, mc.Tokens.FontWeightNormal);

        int iconWidth = item.Icon.HasValue ? 18 : 0;
        int iconGap = item.Icon.HasValue ? 6 : 0;
        int badgeWidth = item.Badge is not null ? 24 : 0;
        int badgeGap = item.Badge is not null ? 6 : 0;
        int closeWidth = item.IsClosable ? 18 : 0;
        int closeGap = item.IsClosable ? 6 : 0;

        var pad = GetHeaderPadding(mc.Position);
        int totalWidth = pad.Horizontal + iconWidth + iconGap + (int)MathF.Ceiling(textWidth)
            + badgeGap + badgeWidth + closeGap + closeWidth;
        int totalHeight = pad.Vertical + Math.Max((int)MathF.Ceiling(textHeight), 20);
        return new Size(totalWidth, totalHeight);
    }

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        if (rc.Position == TabPosition.Top)
            PaintTop(ctx, rc);
        else
            PaintLeft(ctx, rc);
    }

    private static void PaintTop(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.Border);

        var accent = rc.Tokens.Primary.Base;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            if (isHovered)
                ctx.FillRectangle(b.X, b.Y, b.Width, b.Height, rc.Tokens.Surface2);

            var textColor = tab.IsEnabled
                ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
                : rc.Tokens.ForegroundMuted;
            var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;
            rc.Renderer.DrawText(ctx, tab.Header, textColor, b.X, b.Y, b.Width, b.Height,
                rc.Tokens.FontSizeMd, weight, hAlign: 1, vAlign: 1);

            if (isActive)
                ctx.FillRectangle(b.X, b.Y + b.Height - 2, b.Width, 2, accent);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRectangle(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, ring.Color, thickness: 2f);
            }
        }
    }

    private static void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepX = rc.StripBounds.X + rc.StripBounds.Width;
        ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, rc.StripBounds.Y + rc.StripBounds.Height, rc.Tokens.Border);

        var accent = rc.Tokens.Primary.Base;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            if (isHovered)
                ctx.FillRectangle(b.X, b.Y, b.Width, b.Height, rc.Tokens.Surface2);

            var textColor = tab.IsEnabled
                ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
                : rc.Tokens.ForegroundMuted;
            var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;
            rc.Renderer.DrawText(ctx, tab.Header, textColor, b.X + 12, b.Y, b.Width - 24, b.Height,
                rc.Tokens.FontSizeMd, weight, hAlign: 0, vAlign: 1);

            if (isActive)
                ctx.FillRectangle(b.X + b.Width - 2, b.Y, 2, b.Height, accent);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRectangle(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, ring.Color, thickness: 2f);
            }
        }
    }
}

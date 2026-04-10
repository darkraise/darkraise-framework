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

        int iconWidth = item.Icon.HasValue ? TabGlyphLayout.IconSize : 0;
        int iconGap = item.Icon.HasValue ? TabGlyphLayout.IconGap : 0;
        int badgeWidth = item.Badge is not null ? TabGlyphLayout.BadgeMinWidth + 4 : 0;
        int badgeGap = item.Badge is not null ? TabGlyphLayout.BadgeGap : 0;
        int closeWidth = item.IsClosable ? TabGlyphLayout.CloseSize : 0;
        int closeGap = item.IsClosable ? TabGlyphLayout.CloseGap : 0;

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

    private void PaintTop(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.Border);

        var accent = rc.Tokens.Primary.Base;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Horizontal;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            if (isHovered)
                ctx.FillRectangle(b.X, b.Y, b.Width, b.Height, rc.Tokens.Surface2);

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
                    : rc.Tokens.ForegroundMuted;
                var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;

                TabGlyphLayout.PaintHeaderContent(
                    ctx, tab, b, horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: rc.Tokens.ForegroundMuted,
                    badgeFill: accent,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight);
            }

            if (isActive)
                ctx.FillRectangle(b.X, b.Y + b.Height - 2, b.Width, 2, accent);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRectangle(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, ring.Color, thickness: 2f);
            }
        }
    }

    private void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepX = rc.StripBounds.X + rc.StripBounds.Width;
        ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, rc.StripBounds.Y + rc.StripBounds.Height, rc.Tokens.Border);

        var accent = rc.Tokens.Primary.Base;
        int horizontalPad = GetHeaderPadding(TabPosition.Left).Horizontal;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            if (isHovered)
                ctx.FillRectangle(b.X, b.Y, b.Width, b.Height, rc.Tokens.Surface2);

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
                    : rc.Tokens.ForegroundMuted;
                var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;

                TabGlyphLayout.PaintHeaderContent(
                    ctx, tab, b, horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: rc.Tokens.ForegroundMuted,
                    badgeFill: accent,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight);
            }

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

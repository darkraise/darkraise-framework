namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class ElevatedTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) =>
        new(horizontal: 16, vertical: 8);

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
        float radius = rc.Tokens.RadiusMd;
        var corners = new CornerRadius(radius, radius, 0, 0);
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Horizontal;

        int activeX = 0, activeW = 0;
        if (rc.ActiveIndex >= 0 && rc.ActiveIndex < rc.TabBounds.Count)
        {
            var ab = rc.TabBounds[rc.ActiveIndex];
            activeX = ab.X;
            activeW = ab.Width;
        }

        if (activeW > 0)
        {
            if (activeX > rc.StripBounds.X)
                ctx.DrawLine(rc.StripBounds.X, sepY, activeX, sepY, rc.Tokens.Border);
            if (activeX + activeW < rc.StripBounds.X + rc.StripBounds.Width)
                ctx.DrawLine(activeX + activeW, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.Border);
        }
        else
        {
            ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.Border);
        }

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            var fill = isActive ? rc.Tokens.Surface1 : (isHovered ? rc.Tokens.Surface3 : rc.Tokens.Surface2);
            ctx.FillRoundedRect(b.X, b.Y, b.Width, b.Height, corners, fill);

            if (isActive)
                ctx.FillRectangle(b.X, sepY, b.Width, 1, rc.Tokens.Surface1);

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
                    badgeFill: rc.Tokens.Primary.Base,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight);
            }

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, corners, ring.Color, thickness: 2f);
            }
        }
    }

    private void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float radius = rc.Tokens.RadiusMd;
        var corners = new CornerRadius(radius, 0, 0, radius);
        float sepX = rc.StripBounds.X + rc.StripBounds.Width;
        int horizontalPad = GetHeaderPadding(TabPosition.Left).Horizontal;

        int activeY = 0, activeH = 0;
        if (rc.ActiveIndex >= 0 && rc.ActiveIndex < rc.TabBounds.Count)
        {
            var ab = rc.TabBounds[rc.ActiveIndex];
            activeY = ab.Y;
            activeH = ab.Height;
        }

        if (activeH > 0)
        {
            if (activeY > rc.StripBounds.Y)
                ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, activeY, rc.Tokens.Border);
            if (activeY + activeH < rc.StripBounds.Y + rc.StripBounds.Height)
                ctx.DrawLine(sepX, activeY + activeH, sepX, rc.StripBounds.Y + rc.StripBounds.Height, rc.Tokens.Border);
        }
        else
        {
            ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, rc.StripBounds.Y + rc.StripBounds.Height, rc.Tokens.Border);
        }

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            var fill = isActive ? rc.Tokens.Surface1 : (isHovered ? rc.Tokens.Surface3 : rc.Tokens.Surface2);
            ctx.FillRoundedRect(b.X, b.Y, b.Width, b.Height, corners, fill);

            if (isActive)
                ctx.FillRectangle(sepX, b.Y, 1, b.Height, rc.Tokens.Surface1);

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
                    badgeFill: rc.Tokens.Primary.Base,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight);
            }

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, corners, ring.Color, thickness: 2f);
            }
        }
    }
}

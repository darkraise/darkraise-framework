namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class SegmentedTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => position == TabPosition.Top;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) =>
        new(horizontal: 10, vertical: 6);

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
        int totalHeight = pad.Vertical + Math.Max((int)MathF.Ceiling(textHeight), 18);
        return new Size(totalWidth, totalHeight);
    }

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float outerRadius = rc.Tokens.RadiusLg;
        ctx.FillRoundedRect(rc.StripBounds.X, rc.StripBounds.Y, rc.StripBounds.Width, rc.StripBounds.Height,
            outerRadius, rc.Tokens.Surface1);

        float innerRadius = rc.Tokens.RadiusMd;
        const int inset = 2;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Horizontal;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            int ix = b.X + inset;
            int iy = b.Y + inset;
            int iw = b.Width - inset * 2;
            int ih = b.Height - inset * 2;

            if (isActive)
                ctx.FillRoundedRect(ix, iy, iw, ih, innerRadius, rc.Tokens.Surface3);
            else if (isHovered)
                ctx.FillRoundedRect(ix, iy, iw, ih, innerRadius, rc.Tokens.Surface2);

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
                ctx.DrawRoundedRect(ix, iy, iw, ih, innerRadius, ring.Color, thickness: 2f);
            }
        }
    }
}

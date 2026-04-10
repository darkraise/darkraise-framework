namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class PillsTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) =>
        new(horizontal: 14, vertical: 7);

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
        const int inset = 2;
        int horizontalPad = GetHeaderPadding(rc.Position).Horizontal;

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
            if (iw <= 0 || ih <= 0) continue;

            float radius = Math.Min(iw, ih) / 2f;

            Color textColor;
            if (isActive)
            {
                ctx.FillRoundedRect(ix, iy, iw, ih, radius, rc.Tokens.Foreground);
                textColor = rc.Tokens.Background;
            }
            else if (isHovered)
            {
                ctx.FillRoundedRect(ix, iy, iw, ih, radius, rc.Tokens.Surface2);
                textColor = rc.Tokens.ForegroundMuted;
            }
            else
            {
                textColor = rc.Tokens.ForegroundMuted;
            }

            if (!tab.IsEnabled)
                textColor = rc.Tokens.ForegroundMuted;

            if (tab.HeaderTemplate is null)
            {
                var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;

                // On an active pill, foreground is inverted to Background — apply the same
                // inversion to the close glyph and the badge text so they stay legible.
                var closeColor = isActive ? rc.Tokens.Background : rc.Tokens.ForegroundMuted;
                var badgeFill = isActive ? rc.Tokens.Background : rc.Tokens.Primary.Base;
                var badgeText = isActive ? rc.Tokens.Foreground : rc.Tokens.Primary.Foreground;

                TabGlyphLayout.PaintHeaderContent(
                    ctx, tab, b, horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: closeColor,
                    badgeFill: badgeFill,
                    badgeText: badgeText,
                    fontWeight: weight);
            }

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(ix, iy, iw, ih, radius, ring.Color, thickness: 2f);
            }
        }
    }
}

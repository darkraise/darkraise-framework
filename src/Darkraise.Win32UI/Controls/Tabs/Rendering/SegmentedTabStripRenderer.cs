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

        int iconWidth = item.Icon.HasValue ? 16 : 0;
        int iconGap = item.Icon.HasValue ? 6 : 0;
        int badgeWidth = item.Badge is not null ? 22 : 0;
        int badgeGap = item.Badge is not null ? 6 : 0;

        var pad = GetHeaderPadding(mc.Position);
        int totalWidth = pad.Horizontal + iconWidth + iconGap + (int)MathF.Ceiling(textWidth)
            + badgeGap + badgeWidth;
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

            var textColor = tab.IsEnabled
                ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
                : rc.Tokens.ForegroundMuted;
            var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;
            rc.Renderer.DrawText(ctx, tab.Header, textColor, b.X, b.Y, b.Width, b.Height,
                rc.Tokens.FontSizeMd, weight, hAlign: 1, vAlign: 1);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(ix, iy, iw, ih, innerRadius, ring.Color, thickness: 2f);
            }
        }
    }
}

namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class SegmentedTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => position == TabPosition.Top;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 10, vertical: 6);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 18);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float outerRadius = rc.Tokens.RadiusLg;
        ctx.FillRoundedRect(
            rc.StripBounds.X,
            rc.StripBounds.Y,
            rc.StripBounds.Width,
            rc.StripBounds.Height,
            outerRadius,
            rc.Tokens.SurfaceSunken
        );

        float innerRadius = rc.Tokens.RadiusMd;
        const int inset = 2;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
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
                    ctx,
                    tab,
                    b,
                    horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: rc.Tokens.ForegroundMuted,
                    badgeFill: rc.Tokens.Primary.Base,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight
                );
            }

            if (isFocused)
            {
                var ring = FocusRing.Inset(rc.Tokens);
                float ringInset = -ring.Offset;
                ctx.DrawRoundedRect(
                    ix + ringInset,
                    iy + ringInset,
                    iw - ringInset * 2,
                    ih - ringInset * 2,
                    MathF.Max(innerRadius - ringInset, 0),
                    ring.Color,
                    ring.Width
                );
            }
        }
    }
}

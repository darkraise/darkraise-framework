namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class PillsTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 14, vertical: 7);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 18);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        const int inset = 2;
        int horizontalPad = GetHeaderPadding(rc.Position).Left;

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
            if (iw <= 0 || ih <= 0)
                continue;

            float radius = Math.Min(iw, ih) / 2f;

            Color textColor;
            if (isActive)
            {
                ctx.FillRoundedRect(ix, iy, iw, ih, radius, rc.Tokens.Primary.Base);
                textColor = rc.Tokens.Primary.Foreground;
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

                var closeColor = isActive ? rc.Tokens.Primary.Foreground : rc.Tokens.ForegroundMuted;
                var badgeFill = isActive ? rc.Tokens.Primary.Foreground : rc.Tokens.Primary.Base;
                var badgeText = isActive ? rc.Tokens.Primary.Base : rc.Tokens.Primary.Foreground;

                var insetBounds = new Rectangle(ix, iy, iw, ih);
                TabGlyphLayout.PaintHeaderContent(
                    ctx,
                    tab,
                    insetBounds,
                    horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: closeColor,
                    badgeFill: badgeFill,
                    badgeText: badgeText,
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
                    MathF.Max(radius - ringInset, 0),
                    ring.Color,
                    ring.Width
                );
            }
        }
    }
}

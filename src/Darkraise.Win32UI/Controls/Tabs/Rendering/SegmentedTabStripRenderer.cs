using System.Collections.Generic;

namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public sealed class SegmentedTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 10, vertical: 6);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 18);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float outerRadius = rc.Tokens.RadiusLg;

        // The container hugs the segments' bounding box (clamped to the strip), so a Left strip — where the
        // stacked segments don't fill the full strip height — gets a compact rounded container, not a tall
        // empty one. For a Top strip the segments fill the strip, so this is just the strip bounds.
        var container = SegmentsBounds(rc.TabBounds, rc.StripBounds);
        ctx.FillRoundedRect(container.X, container.Y, container.Width, container.Height, outerRadius, rc.Tokens.SurfaceSunken);

        float innerRadius = rc.Tokens.RadiusMd;
        const int inset = 2;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            if (!rc.IsDrawn(i))
                continue;
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;
            bool closeHovered = i == rc.CloseHoverIndex;

            int ix = b.X + inset;
            int iy = b.Y + inset;
            int iw = b.Width - inset * 2;
            int ih = b.Height - inset * 2;

            if (isActive)
            {
                // Accent base + Surface3 inset by 1px = a crisp 1px accent border. Aligned fills stay
                // sharp, unlike a stroked rounded rect whose anti-aliased corners read as ~2px.
                ctx.FillRoundedRect(ix, iy, iw, ih, innerRadius, rc.Tokens.Primary.Base);
                ctx.FillRoundedRect(ix + 1, iy + 1, iw - 2, ih - 2, MathF.Max(innerRadius - 1, 0), rc.Tokens.Surface3);
            }
            else if (isHovered)
                ctx.FillRoundedRect(ix, iy, iw, ih, innerRadius, rc.Tokens.Surface2);

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Primary.Base : rc.Tokens.ForegroundMuted)
                    : rc.Tokens.ForegroundSubtle;
                var weight = isActive ? rc.Tokens.FontWeightBold : rc.Tokens.FontWeightNormal;

                rc.RecordTrimmed(
                    i,
                    TabGlyphLayout.PaintHeaderContent(
                        ctx,
                        tab,
                        b,
                        horizontalPad,
                        tokens: rc.Tokens,
                        textColor: textColor,
                        iconColor: textColor,
                        closeColor: closeHovered ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted,
                        closeHoverFill: closeHovered ? rc.Tokens.OnColorHoverOverlay : (Color?)null,
                        badgeFill: rc.Tokens.Primary.Base,
                        badgeText: rc.Tokens.Primary.Foreground,
                        fontWeight: weight,
                        showClose: rc.ShowsClose(i)
                    )
                );
            }

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);

                // §6 two-part treatment: the 1px opaque InnerColor ring sits flush at the segment's own
                // (pill) bounds — the same ix/iy/iw/ih rect the active/hover fill above uses — and the
                // translucent halo keeps its existing Offset-grown position outside it (already lands on the
                // tab's outer bounds `b`, unchanged from before this fix), mirroring how
                // VisualTreeRenderer.PaintFocusRing composes the two strokes.
                if (ring.InnerColor is { } innerColor)
                    ctx.DrawRoundedRect(ix, iy, iw, ih, innerRadius, innerColor, ring.InnerWidth);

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

    private static Rectangle SegmentsBounds(IReadOnlyList<Rectangle> tabs, Rectangle strip)
    {
        if (tabs.Count == 0)
            return strip;

        int x = int.MaxValue,
            y = int.MaxValue,
            right = int.MinValue,
            bottom = int.MinValue;
        foreach (var t in tabs)
        {
            x = System.Math.Min(x, t.X);
            y = System.Math.Min(y, t.Y);
            right = System.Math.Max(right, t.X + t.Width);
            bottom = System.Math.Max(bottom, t.Y + t.Height);
        }

        // Clamp to the strip so scrolled-off segments don't stretch the container.
        x = System.Math.Max(x, strip.X);
        y = System.Math.Max(y, strip.Y);
        right = System.Math.Min(right, strip.X + strip.Width);
        bottom = System.Math.Min(bottom, strip.Y + strip.Height);
        return new Rectangle(x, y, System.Math.Max(0, right - x), System.Math.Max(0, bottom - y));
    }
}

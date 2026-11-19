namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Flat strip (Top only): the active tab is raised with a 2 px accent line along its top edge, the others are
/// sunken, and 1 px lines separate neighbours. The accent line is the only use of the primary colour.
/// </summary>
public sealed class FlatTabStripRenderer : ITabStripRenderer
{
    private const int AccentHeight = 2;

    public bool SupportsPosition(TabPosition position) => position == TabPosition.Top;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 12, vertical: 6);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 20);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;
        var tokens = rc.Tokens;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            if (!rc.IsDrawn(i))
                continue;
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            if (b.Width <= 0)
                continue;
            bool isActive = i == rc.ActiveIndex;
            bool closeHovered = i == rc.CloseHoverIndex;
            bool showClose = rc.ShowsClose(i);
            var closeColor = closeHovered ? tokens.Foreground : tokens.ForegroundMuted;
            Color? closeHoverFill = closeHovered ? tokens.OnColorHoverOverlay : null;

            ctx.FillRectangle(b.X, b.Y, b.Width, b.Height, isActive ? tokens.SurfaceRaised : tokens.SurfaceSunken);
            if (isActive)
                ctx.FillRectangle(b.X, b.Y, b.Width, AccentHeight, tokens.Primary.Base);
            if (i < rc.Tabs.Count - 1)
                ctx.FillRectangle(b.X + b.Width - 1, b.Y, 1, b.Height, tokens.BorderSubtle);

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled ? (isActive ? tokens.Foreground : tokens.ForegroundMuted) : tokens.ForegroundSubtle;
                rc.RecordTrimmed(
                    i,
                    TabGlyphLayout.PaintHeaderContent(
                        ctx,
                        tab,
                        b,
                        horizontalPad,
                        tokens: tokens,
                        textColor: textColor,
                        iconColor: textColor,
                        closeColor: closeColor,
                        badgeFill: tokens.Primary.Base,
                        badgeText: tokens.Primary.Foreground,
                        fontWeight: isActive ? tokens.FontWeightBold : tokens.FontWeightNormal,
                        closeHoverFill: closeHoverFill,
                        showClose: showClose
                    )
                );
            }
            else if (tab.IsClosable && showClose)
            {
                // The template owns the label and icon; the strip still owns the close glyph, so it stays gated.
                var parts = TabGlyphLayout.Compute(b, tab, horizontalPad, measuredBadgeTextWidth: 0);
                if (parts.HasClose)
                    TabGlyphLayout.PaintCloseGlyph(ctx, parts.CloseRect, closeColor, tokens, closeHoverFill);
            }

            if (rc.HasKeyboardFocus && i == rc.FocusIndex)
                PaintFocusRing(ctx, b, rc);
        }
    }

    private static void PaintFocusRing(IDrawingContext ctx, Rectangle b, in TabStripRenderContext rc)
    {
        var ring = FocusRing.Default(rc.Tokens);
        float innerX = b.X + 1,
            innerY = b.Y + 1,
            innerW = b.Width - 2,
            innerH = b.Height - 2;
        if (ring.InnerColor is { } innerColor)
            ctx.DrawRectangle(innerX, innerY, innerW, innerH, innerColor, ring.InnerWidth);
        ctx.DrawRectangle(
            innerX - ring.Offset,
            innerY - ring.Offset,
            innerW + ring.Offset * 2,
            innerH + ring.Offset * 2,
            ring.Color,
            ring.Width
        );
    }
}

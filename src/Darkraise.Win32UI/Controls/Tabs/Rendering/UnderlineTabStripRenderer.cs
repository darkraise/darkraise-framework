namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public sealed class UnderlineTabStripRenderer : ITabStripRenderer
{
    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 12, vertical: 6);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 20);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        if (rc.Position == TabPosition.Top)
            PaintTop(ctx, rc);
        else
            PaintLeft(ctx, rc);
    }

    // The accent as text can sit under 4.5:1 on a light surface (Orange is 3.35:1), so the label is walked to the floor.
    private static Color ActiveLabel(in TabStripRenderContext rc) =>
        ColorHelper.EnsureContrast(rc.Tokens.Primary.Base, rc.Tokens.FillOf(rc.HostSurface) ?? rc.Tokens.SurfaceBase, 4.5);

    private void PaintTop(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.BorderSubtle);

        var accent = rc.Tokens.Primary.Base;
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

            if (isHovered)
                // ON-18: one visible step above the strip's actual host (navigation.md Underline
                // hover = Surface1 on the page; §3.1 lifts it on higher hosts).
                ctx.FillRoundedRectTopBottom(
                    b.X,
                    b.Y,
                    b.Width,
                    b.Height,
                    rc.Tokens.RadiusMd,
                    rc.Tokens.HoverStepFor(rc.HostSurface),
                    roundTop: true,
                    roundBottom: false
                );

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? ActiveLabel(rc) : rc.Tokens.ForegroundMuted)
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
                        badgeFill: accent,
                        badgeText: rc.Tokens.Primary.Foreground,
                        fontWeight: weight,
                        showClose: rc.ShowsClose(i)
                    )
                );
            }

            if (isActive)
                ctx.FillRectangle(b.X, b.Y + b.Height - 2, b.Width, 2, accent);

            if (isFocused)
                PaintFocusRing(ctx, b, rc.Tokens);
        }
    }

    private void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepX = rc.StripBounds.X + rc.StripBounds.Width;
        ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, rc.StripBounds.Y + rc.StripBounds.Height, rc.Tokens.BorderSubtle);

        var accent = rc.Tokens.Primary.Base;
        int horizontalPad = GetHeaderPadding(TabPosition.Left).Left;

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

            // Active rows carry the nav-row recipe — SelectionFill fill + 1px Primary border, uniform
            // rounding like the Sidebar recipe — instead of the banned accent side rail (design-system.md
            // §2). The fill uses the inset-fill-plus-centred-stroke pattern VisualTreeRenderer.PaintBoxChrome
            // uses for translucent bordered boxes: the body is inset by the stroke width so a
            // translucent SelectionFill never composites over the border it sits inside.
            if (isActive)
            {
                const float borderWidth = 1f;
                float radius = rc.Tokens.RadiusMd;
                float innerRadius = MathF.Max(0, radius - borderWidth);
                ctx.FillRoundedRect(
                    b.X + borderWidth,
                    b.Y + borderWidth,
                    b.Width - borderWidth * 2,
                    b.Height - borderWidth * 2,
                    innerRadius,
                    rc.Tokens.SelectionFill
                );
                ctx.DrawRoundedRect(b.X, b.Y, b.Width, b.Height, radius, rc.Tokens.Primary.Base, borderWidth);
            }
            else if (isHovered)
                // Left strip: round the outer (left) corners, square the inner edge where the indicator sits.
                // ON-18: host-relative step, matching the top strip.
                ctx.FillRoundedRectSides(
                    b.X,
                    b.Y,
                    b.Width,
                    b.Height,
                    rc.Tokens.RadiusMd,
                    rc.Tokens.HoverStepFor(rc.HostSurface),
                    roundLeft: true,
                    roundRight: false
                );

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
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
                        badgeFill: accent,
                        badgeText: rc.Tokens.Primary.Foreground,
                        fontWeight: weight,
                        showClose: rc.ShowsClose(i)
                    )
                );
            }

            if (isFocused)
                PaintFocusRing(ctx, b, rc.Tokens);
        }
    }

    /// <summary>
    /// design-system.md §6 two-part treatment, adapted to this renderer's existing inset-by-1 focus outline
    /// (unchanged position — see design-system.md §6's focus-visible recipe): the 1px opaque
    /// <see cref="FocusRing.InnerColor"/> ring stays exactly where the single-stroke ring used to sit, and the
    /// translucent halo grows outward from it by <see cref="FocusRing.Offset"/> — the same relationship
    /// <c>VisualTreeRenderer.PaintFocusRing</c> uses to keep the two strokes flush with no gap or overlap.
    /// </summary>
    private static void PaintFocusRing(IDrawingContext ctx, Rectangle b, ThemeTokens tokens)
    {
        var ring = FocusRing.Default(tokens);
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

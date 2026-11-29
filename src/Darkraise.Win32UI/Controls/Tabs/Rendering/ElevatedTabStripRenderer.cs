namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Visual-Studio-style tabs: the selected tab is framed with an accent border on every edge except the
/// one touching the content, which it opens into; the content area carries the same accent border (the
/// control closes the remaining three edges in its foreground pass). Tab backgrounds use the theme radius
/// and sit flush with the top of the strip container, which is itself rounded to match.
/// </summary>
public sealed class ElevatedTabStripRenderer : ITabStripRenderer
{
    private const float Frame = 1f; // accent border thickness on the active tab (matches the 1px content edges)

    [ThemeExempt(
        "the zero corners square the bottom edge where a top-positioned tab/strip merges flush into the content "
            + "area (VS-style open frame); the rounded corners track Tokens.RadiusMd"
    )]
    private static CornerRadius TopOpenFrame(float topLeft, float topRight) => new(topLeft, topRight, 0, 0);

    [ThemeExempt(
        "the zero corners square the right edge where a left-positioned tab/strip merges flush into the content "
            + "area (VS-style open frame); the rounded corners track Tokens.RadiusMd"
    )]
    private static CornerRadius LeftOpenFrame(float topLeft, float bottomLeft) => new(topLeft, 0, 0, bottomLeft);

    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 16, vertical: 6);

    public Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc) =>
        TabGlyphLayout.MeasureHeader(item, ctx, in mc, GetHeaderPadding(mc.Position), minTextHeight: 20);

    public void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        if (rc.Position == TabPosition.Top)
            PaintTop(ctx, rc);
        else
            PaintLeft(ctx, rc);
    }

    private void PaintTop(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        var accent = rc.Tokens.Primary.Base;
        float radius = rc.Tokens.RadiusMd;
        var corners = TopOpenFrame(radius, radius); // rounded top, square bottom
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;

        // Strip container backdrop, rounded on its top corners to match the theme radius.
        ctx.FillRoundedRect(
            rc.StripBounds.X,
            rc.StripBounds.Y,
            rc.StripBounds.Width,
            rc.StripBounds.Height,
            corners,
            rc.Tokens.SurfaceSunken
        );

        // The content's top edge — which runs along the bottom of the non-selected tabs and connects to the
        // active tab — is drawn by the control in OnPaintForeground so it stays crisp on top of the content
        // and is never clipped at the strip's bottom edge. Here we only paint the tabs themselves.
        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            if (!rc.IsDrawn(i))
                continue;
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            // Tabs sit flush with the top of the strip (no gap).
            var vb = b;

            if (isActive)
            {
                // Accent base, then the surface inset on top/left/right but flush at the bottom — an
                // accent frame with an open bottom that merges into the content area.
                ctx.FillRoundedRect(vb.X, vb.Y, vb.Width, vb.Height, corners, accent);
                var inner = TopOpenFrame(MathF.Max(radius - Frame, 0), MathF.Max(radius - Frame, 0));
                ctx.FillRoundedRect(
                    vb.X + Frame,
                    vb.Y + Frame,
                    vb.Width - 2 * Frame,
                    vb.Height - Frame,
                    inner,
                    rc.Tokens.SurfaceBase
                );
            }
            else
            {
                ctx.FillRoundedRect(
                    vb.X,
                    vb.Y,
                    vb.Width,
                    vb.Height,
                    corners,
                    isHovered ? rc.Tokens.Surface3 : rc.Tokens.SurfaceSunken
                );
            }

            rc.RecordTrimmed(
                i,
                PaintHeader(ctx, tab, vb, horizontalPad, isActive, closeHovered: i == rc.CloseHoverIndex, rc.ShowsClose(i), rc)
            );

            if (isFocused)
                PaintFocusRing(ctx, vb, corners, rc.Tokens);
        }
    }

    private void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        var accent = rc.Tokens.Primary.Base;
        float radius = rc.Tokens.RadiusMd;
        var corners = LeftOpenFrame(radius, radius); // rounded left, square right
        int horizontalPad = GetHeaderPadding(TabPosition.Left).Left;

        // Strip container backdrop, rounded on its left corners to match the theme radius.
        ctx.FillRoundedRect(
            rc.StripBounds.X,
            rc.StripBounds.Y,
            rc.StripBounds.Width,
            rc.StripBounds.Height,
            corners,
            rc.Tokens.SurfaceSunken
        );

        // The content's left edge (running along the non-selected tabs' right edge) is drawn by the control
        // in OnPaintForeground; here we only paint the tabs.
        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            if (!rc.IsDrawn(i))
                continue;
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            // Tabs sit flush with the left of the strip (no gap).
            var vb = b;

            if (isActive)
            {
                // Accent frame open on the right edge, which merges into the content area.
                ctx.FillRoundedRect(vb.X, vb.Y, vb.Width, vb.Height, corners, accent);
                var inner = LeftOpenFrame(MathF.Max(radius - Frame, 0), MathF.Max(radius - Frame, 0));
                ctx.FillRoundedRect(
                    vb.X + Frame,
                    vb.Y + Frame,
                    vb.Width - Frame,
                    vb.Height - 2 * Frame,
                    inner,
                    rc.Tokens.SurfaceBase
                );
            }
            else
            {
                ctx.FillRoundedRect(
                    vb.X,
                    vb.Y,
                    vb.Width,
                    vb.Height,
                    corners,
                    isHovered ? rc.Tokens.Surface3 : rc.Tokens.SurfaceSunken
                );
            }

            rc.RecordTrimmed(
                i,
                PaintHeader(ctx, tab, vb, horizontalPad, isActive, closeHovered: i == rc.CloseHoverIndex, rc.ShowsClose(i), rc)
            );

            if (isFocused)
                PaintFocusRing(ctx, vb, corners, rc.Tokens);
        }
    }

    /// <summary>
    /// design-system.md §6 two-part treatment, adapted to this renderer's existing inset-by-1 focus outline
    /// (unchanged position/rounding — see design-system.md §6's focus-visible recipe): the 1px opaque
    /// <see cref="FocusRing.InnerColor"/> ring stays exactly where the single-stroke ring used to sit, and the
    /// translucent halo grows outward from it by <see cref="FocusRing.Offset"/> — the same relationship
    /// <c>VisualTreeRenderer.PaintFocusRing</c> uses to keep the two strokes flush with no gap or overlap.
    /// </summary>
    private static void PaintFocusRing(IDrawingContext ctx, Rectangle vb, CornerRadius corners, ThemeTokens tokens)
    {
        var ring = FocusRing.Default(tokens);
        float innerX = vb.X + 1,
            innerY = vb.Y + 1,
            innerW = vb.Width - 2,
            innerH = vb.Height - 2;
        if (ring.InnerColor is { } innerColor)
            ctx.DrawRoundedRect(innerX, innerY, innerW, innerH, corners, innerColor, ring.InnerWidth);
        ctx.DrawRoundedRect(
            innerX - ring.Offset,
            innerY - ring.Offset,
            innerW + ring.Offset * 2,
            innerH + ring.Offset * 2,
            corners,
            ring.Color,
            ring.Width
        );
    }

    private static bool PaintHeader(
        IDrawingContext ctx,
        TabItem tab,
        Rectangle vb,
        int horizontalPad,
        bool isActive,
        bool closeHovered,
        bool showClose,
        in TabStripRenderContext rc
    )
    {
        if (tab.HeaderTemplate is not null)
            return false;

        var textColor = tab.IsEnabled
            ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted)
            : rc.Tokens.ForegroundSubtle;
        var weight = isActive ? rc.Tokens.FontWeightBold : rc.Tokens.FontWeightNormal;

        return TabGlyphLayout.PaintHeaderContent(
            ctx,
            tab,
            vb,
            horizontalPad,
            tokens: rc.Tokens,
            textColor: textColor,
            iconColor: textColor,
            closeColor: closeHovered ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted,
            badgeFill: rc.Tokens.Primary.Base,
            badgeText: rc.Tokens.Primary.Foreground,
            fontWeight: weight,
            closeHoverFill: closeHovered ? rc.Tokens.OnColorHoverOverlay : (Color?)null,
            showClose: showClose
        );
    }
}

namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Visual-Studio-style tabs: the selected tab is framed with an accent border on every edge except the
/// one touching the content, which it opens into; the content area carries the same accent border (the
/// control closes the remaining three edges in its foreground pass). Tab backgrounds use the theme radius
/// and sit a few pixels below the top of the strip.
/// </summary>
public sealed class ElevatedTabStripRenderer : ITabStripRenderer
{
    private const int Gap = 5; // gap between the tab and the leading edge of the strip
    private const float Frame = 1.5f; // accent border thickness on the active tab

    public bool SupportsPosition(TabPosition position) => true;

    public TabHeaderPadding GetHeaderPadding(TabPosition position) => new(horizontal: 16, vertical: 8);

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
        ctx.FillRectangle(
            rc.StripBounds.X,
            rc.StripBounds.Y,
            rc.StripBounds.Width,
            rc.StripBounds.Height,
            rc.Tokens.SurfaceSunken
        );

        var accent = rc.Tokens.Primary.Base;
        float radius = rc.Tokens.RadiusMd;
        var corners = new CornerRadius(radius, radius, 0, 0); // rounded top, square bottom
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;

        int activeX = 0,
            activeW = 0;
        if (rc.ActiveIndex >= 0 && rc.ActiveIndex < rc.TabBounds.Count)
        {
            var ab = rc.TabBounds[rc.ActiveIndex];
            activeX = ab.X;
            activeW = ab.Width;
        }

        // Content's top edge (the strip bottom), accented, with a gap under the active tab so the selected
        // tab opens into the content — the continuous Visual-Studio outline.
        if (activeW > 0)
        {
            if (activeX > rc.StripBounds.X)
                ctx.DrawLine(rc.StripBounds.X, sepY, activeX, sepY, accent);
            if (activeX + activeW < rc.StripBounds.X + rc.StripBounds.Width)
                ctx.DrawLine(activeX + activeW, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, accent);
        }
        else
        {
            ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, accent);
        }

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            // Inset from the strip's top; the bottom still reaches sepY so the active tab can open into content.
            var vb = new Rectangle(b.X, b.Y + Gap, b.Width, b.Height - Gap);

            if (isActive)
            {
                // Accent base, then the surface inset on top/left/right but flush at the bottom — an
                // accent frame with an open bottom that merges into the content area.
                ctx.FillRoundedRect(vb.X, vb.Y, vb.Width, vb.Height, corners, accent);
                var inner = new CornerRadius(MathF.Max(radius - Frame, 0), MathF.Max(radius - Frame, 0), 0, 0);
                ctx.FillRoundedRect(
                    vb.X + Frame,
                    vb.Y + Frame,
                    vb.Width - 2 * Frame,
                    vb.Height - Frame,
                    inner,
                    rc.Tokens.SurfaceBase
                );
                ctx.FillRectangle(vb.X + Frame, sepY, vb.Width - 2 * Frame, 1, rc.Tokens.SurfaceBase);
            }
            else
            {
                ctx.FillRoundedRect(
                    vb.X,
                    vb.Y,
                    vb.Width,
                    vb.Height,
                    corners,
                    isHovered ? rc.Tokens.Surface3 : rc.Tokens.Surface2
                );
            }

            PaintHeader(ctx, tab, vb, horizontalPad, isActive, rc);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(vb.X + 1, vb.Y + 1, vb.Width - 2, vb.Height - 2, corners, ring.Color, thickness: 2f);
            }
        }
    }

    private void PaintLeft(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        ctx.FillRectangle(
            rc.StripBounds.X,
            rc.StripBounds.Y,
            rc.StripBounds.Width,
            rc.StripBounds.Height,
            rc.Tokens.SurfaceSunken
        );

        var accent = rc.Tokens.Primary.Base;
        float radius = rc.Tokens.RadiusMd;
        var corners = new CornerRadius(radius, 0, 0, radius); // rounded left, square right
        float sepX = rc.StripBounds.X + rc.StripBounds.Width;
        int horizontalPad = GetHeaderPadding(TabPosition.Left).Left;

        int activeY = 0,
            activeH = 0;
        if (rc.ActiveIndex >= 0 && rc.ActiveIndex < rc.TabBounds.Count)
        {
            var ab = rc.TabBounds[rc.ActiveIndex];
            activeY = ab.Y;
            activeH = ab.Height;
        }

        if (activeH > 0)
        {
            if (activeY > rc.StripBounds.Y)
                ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, activeY, accent);
            if (activeY + activeH < rc.StripBounds.Y + rc.StripBounds.Height)
                ctx.DrawLine(sepX, activeY + activeH, sepX, rc.StripBounds.Y + rc.StripBounds.Height, accent);
        }
        else
        {
            ctx.DrawLine(sepX, rc.StripBounds.Y, sepX, rc.StripBounds.Y + rc.StripBounds.Height, accent);
        }

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;

            var vb = new Rectangle(b.X + Gap, b.Y, b.Width - Gap, b.Height);

            if (isActive)
            {
                // Accent frame open on the right edge, which merges into the content area.
                ctx.FillRoundedRect(vb.X, vb.Y, vb.Width, vb.Height, corners, accent);
                var inner = new CornerRadius(MathF.Max(radius - Frame, 0), 0, 0, MathF.Max(radius - Frame, 0));
                ctx.FillRoundedRect(
                    vb.X + Frame,
                    vb.Y + Frame,
                    vb.Width - Frame,
                    vb.Height - 2 * Frame,
                    inner,
                    rc.Tokens.SurfaceBase
                );
                ctx.FillRectangle(sepX, vb.Y + Frame, 1, vb.Height - 2 * Frame, rc.Tokens.SurfaceBase);
            }
            else
            {
                ctx.FillRoundedRect(
                    vb.X,
                    vb.Y,
                    vb.Width,
                    vb.Height,
                    corners,
                    isHovered ? rc.Tokens.Surface3 : rc.Tokens.Surface2
                );
            }

            PaintHeader(ctx, tab, vb, horizontalPad, isActive, rc);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRoundedRect(vb.X + 1, vb.Y + 1, vb.Width - 2, vb.Height - 2, corners, ring.Color, thickness: 2f);
            }
        }
    }

    private static void PaintHeader(
        IDrawingContext ctx,
        TabItem tab,
        Rectangle vb,
        int horizontalPad,
        bool isActive,
        in TabStripRenderContext rc
    )
    {
        if (tab.HeaderTemplate is not null)
            return;

        var textColor = tab.IsEnabled ? (isActive ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted) : rc.Tokens.ForegroundMuted;
        var weight = isActive ? rc.Tokens.FontWeightMedium : rc.Tokens.FontWeightNormal;

        TabGlyphLayout.PaintHeaderContent(
            ctx,
            tab,
            vb,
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
}

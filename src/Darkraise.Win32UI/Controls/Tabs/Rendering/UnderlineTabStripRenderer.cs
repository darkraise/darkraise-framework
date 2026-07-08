namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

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

    private void PaintTop(IDrawingContext ctx, in TabStripRenderContext rc)
    {
        float sepY = rc.StripBounds.Y + rc.StripBounds.Height;
        ctx.DrawLine(rc.StripBounds.X, sepY, rc.StripBounds.X + rc.StripBounds.Width, sepY, rc.Tokens.BorderSubtle);

        var accent = rc.Tokens.Primary.Base;
        int horizontalPad = GetHeaderPadding(TabPosition.Top).Left;

        for (int i = 0; i < rc.Tabs.Count; i++)
        {
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;
            bool closeHovered = i == rc.CloseHoverIndex;

            if (isHovered)
                ctx.FillRoundedRectTopBottom(
                    b.X,
                    b.Y,
                    b.Width,
                    b.Height,
                    rc.Tokens.RadiusMd,
                    rc.Tokens.Surface2,
                    roundTop: true,
                    roundBottom: false
                );

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Primary.Base : rc.Tokens.ForegroundMuted)
                    : rc.Tokens.ForegroundSubtle;
                var weight = isActive ? rc.Tokens.FontWeightBold : rc.Tokens.FontWeightNormal;

                TabGlyphLayout.PaintHeaderContent(
                    ctx,
                    tab,
                    b,
                    horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: closeHovered ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted,
                    closeHoverFill: closeHovered ? rc.Tokens.Foreground.WithAlpha(48) : (Color?)null,
                    badgeFill: accent,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight
                );
            }

            if (isActive)
                ctx.FillRectangle(b.X, b.Y + b.Height - 2, b.Width, 2, accent);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRectangle(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, ring.Color, thickness: 2f);
            }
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
            var tab = rc.Tabs[i];
            var b = rc.TabBounds[i];
            bool isActive = i == rc.ActiveIndex;
            bool isHovered = i == rc.HoverIndex && !isActive && tab.IsEnabled;
            bool isFocused = rc.HasKeyboardFocus && i == rc.FocusIndex;
            bool closeHovered = i == rc.CloseHoverIndex;

            // Left strip: round the outer (left) corners, square the inner edge where the indicator sits.
            if (isHovered)
                ctx.FillRoundedRectSides(
                    b.X,
                    b.Y,
                    b.Width,
                    b.Height,
                    rc.Tokens.RadiusMd,
                    rc.Tokens.Surface2,
                    roundLeft: true,
                    roundRight: false
                );

            if (tab.HeaderTemplate is null)
            {
                var textColor = tab.IsEnabled
                    ? (isActive ? rc.Tokens.Primary.Base : rc.Tokens.ForegroundMuted)
                    : rc.Tokens.ForegroundSubtle;
                var weight = isActive ? rc.Tokens.FontWeightBold : rc.Tokens.FontWeightNormal;

                TabGlyphLayout.PaintHeaderContent(
                    ctx,
                    tab,
                    b,
                    horizontalPad,
                    tokens: rc.Tokens,
                    renderer: rc.Renderer,
                    textColor: textColor,
                    iconColor: textColor,
                    closeColor: closeHovered ? rc.Tokens.Foreground : rc.Tokens.ForegroundMuted,
                    closeHoverFill: closeHovered ? rc.Tokens.Foreground.WithAlpha(48) : (Color?)null,
                    badgeFill: accent,
                    badgeText: rc.Tokens.Primary.Foreground,
                    fontWeight: weight
                );
            }

            if (isActive)
                ctx.FillRectangle(b.X + b.Width - 2, b.Y, 2, b.Height, accent);

            if (isFocused)
            {
                var ring = FocusRing.Default(rc.Tokens);
                ctx.DrawRectangle(b.X + 1, b.Y + 1, b.Width - 2, b.Height - 2, ring.Color, thickness: 2f);
            }
        }
    }
}

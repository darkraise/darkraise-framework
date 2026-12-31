namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static class TabGlyphLayout
{
    public const int IconSize = 16;
    public static int IconGap => ThemeManager.Current.SpacingSm;
    public const int BadgeHeight = 16;
    public const int BadgeMinWidth = 20;
    public const int BadgeDotSize = 6;

    /// <summary>Horizontal inset of a badge's text inside its pill. Shared by the desired-width
    /// measure and the layout so a badge cannot be laid out wider than the width reserved for it.</summary>
    [ThemeExempt(
        "not a spacing choice but the pill geometry Compute already used as a bare literal; naming the "
            + "same 10 is what lets the desired-width measure agree with the layout, and promoting it to a "
            + "scale token would change the badge's shape rather than only where it sits"
    )]
    public const int BadgeTextPadding = 10;

    [ThemeExempt(
        "spec is silent on the label-badge gap; 6 matches the spec's own trailing-accessory offset "
            + "(navigation.md: close button 'placed 6px after the label'), so promoting it to a scale token "
            + "would be an unspecced visual change"
    )]
    public const int BadgeGap = 6;

    public const int CloseSize = 16;

    [ThemeExempt("spec'd literal — navigation.md TabControl Anatomy pins the close button 'placed 6px after the label'")]
    public const int CloseGap = 6;

    public const int CloseRightMargin = 8; // distance from the tab's right edge to the close button

    public readonly struct HeaderParts
    {
        public Rectangle IconRect { get; init; }
        public Rectangle TextRect { get; init; }
        public Rectangle BadgeRect { get; init; }
        public Rectangle CloseRect { get; init; }
        public bool HasIcon { get; init; }
        public bool HasBadge { get; init; }
        public bool HasClose { get; init; }
    }

    public static Size MeasureHeader(
        TabItem item,
        IDrawingContext ctx,
        in TabMeasureContext mc,
        TabHeaderPadding padding,
        int minTextHeight
    )
    {
        // Measure with the bold weight so every tab reserves room for the selected (bold) label — the
        // active tab never clips, and widths don't shift when the selection changes. A preview tab
        // reserves bold+italic for the same reason: the slant is wider than the upright it replaces.
        var (textWidth, textHeight) = ThemeRenderer.MeasureText(
            ctx,
            item.Header,
            mc.Tokens.FontSizeMd,
            mc.Tokens.FontWeightBold,
            italic: item.IsPreview
        );

        int iconWidth = item.HasIcon ? IconSize : 0;
        int iconGap = item.HasIcon ? IconGap : 0;

        // Measured the same way Compute lays it out, not as a flat minimum. A word-shaped badge
        // ("dialog") lays out far wider than BadgeMinWidth, and reserving less than that here took
        // the difference out of the header text — so a tab with a badge clipped its own label, which
        // is the one thing the badge is there to qualify.
        int badgeWidth = 0;
        if (item.Badge is not null && item.BadgeStyle == TabBadgeStyle.Dot)
            badgeWidth = BadgeDotSize;
        else if (item.Badge is not null)
        {
            var (badgeTextWidth, _) = ThemeRenderer.MeasureText(ctx, item.Badge, mc.Tokens.FontSizeSm, mc.Tokens.FontWeightBold);
            badgeWidth = Math.Max(BadgeMinWidth, (int)MathF.Ceiling(badgeTextWidth) + BadgeTextPadding);
        }

        int badgeGap = item.Badge is not null ? BadgeGap : 0;
        int closeWidth = item.IsClosable ? CloseSize : 0;
        int closeGap = item.IsClosable ? CloseGap : 0;

        int totalWidth =
            padding.Horizontal
            + iconWidth
            + iconGap
            + (int)MathF.Ceiling(textWidth)
            + badgeGap
            + badgeWidth
            + closeGap
            + closeWidth;
        int totalHeight = padding.Vertical + Math.Max((int)MathF.Ceiling(textHeight), minTextHeight);
        return new Size(totalWidth, totalHeight);
    }

    /// <summary>
    /// Split a tab header rectangle into icon / text / badge / close sub-rectangles.
    /// Layout is: [padding][icon][gap][text grows][gap][badge][gap][close][padding].
    /// </summary>
    public static HeaderParts Compute(Rectangle tabBounds, TabItem item, int horizontalPadding, int measuredBadgeTextWidth)
    {
        int left = tabBounds.X + horizontalPadding;
        int right = tabBounds.X + tabBounds.Width - horizontalPadding;
        int centerY = tabBounds.Y + tabBounds.Height / 2;

        bool hasIcon = item.HasIcon;
        bool hasBadge = item.Badge is not null;
        bool hasClose = item.IsClosable;

        Rectangle iconRect = default;
        Rectangle closeRect = default;
        Rectangle badgeRect = default;

        if (hasIcon)
        {
            iconRect = new Rectangle(left, centerY - IconSize / 2, IconSize, IconSize);
            left += IconSize + IconGap;
        }

        if (hasClose)
        {
            // Pin the close button near the tab's right edge (a small margin, independent of the larger
            // horizontal padding) so it sits at the rightmost of the tab.
            int closeRight = tabBounds.X + tabBounds.Width - CloseRightMargin;
            closeRect = new Rectangle(closeRight - CloseSize, centerY - CloseSize / 2, CloseSize, CloseSize);
            right = closeRight - CloseSize - CloseGap;
        }

        if (hasBadge)
        {
            bool dot = item.BadgeStyle == TabBadgeStyle.Dot;
            int badgeWidth = dot ? BadgeDotSize : Math.Max(BadgeMinWidth, measuredBadgeTextWidth + BadgeTextPadding);
            int badgeHeight = dot ? BadgeDotSize : BadgeHeight;
            badgeRect = new Rectangle(right - badgeWidth, centerY - badgeHeight / 2, badgeWidth, badgeHeight);
            right -= badgeWidth + BadgeGap;
        }

        int textLeft = left;
        int textRight = right;
        int textWidth = Math.Max(0, textRight - textLeft);
        var textRect = new Rectangle(textLeft, tabBounds.Y, textWidth, tabBounds.Height);

        return new HeaderParts
        {
            IconRect = iconRect,
            TextRect = textRect,
            BadgeRect = badgeRect,
            CloseRect = closeRect,
            HasIcon = hasIcon,
            HasBadge = hasBadge,
            HasClose = hasClose,
        };
    }

    /// <summary>
    /// Paint a Lucide-style icon glyph into a rectangle using the SVG path data for <paramref name="kind"/>.
    /// Mirrors the inline pattern used by <c>Icon</c>, <c>MenuPopup</c>, and <c>SegmentedControl</c>.
    /// </summary>
    public static void PaintIcon(
        IDrawingContext ctx,
        IconKind kind,
        Rectangle rect,
        Color color,
        float strokeThickness = IconPainter.DefaultStrokeWidth
    )
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        float scale = rect.Width / 24f;
        if (scale <= 0f)
            return;

        var state = ctx.SaveState();
        ctx.Translate(rect.X, rect.Y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            IconPainter.DeviceStroke(strokeThickness, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }

    private static void PaintBusy(IDrawingContext ctx, Rectangle rect, float degrees, Color color)
    {
        const float Stroke = 2f;
        const float Inset = 2f;
        SpinnerArc.Draw(ctx, rect.X + Inset, rect.Y + Inset, rect.Width - 2 * Inset, Stroke, degrees - 90f, color);
    }

    /// <summary>Paint a close "X" glyph inside <paramref name="rect"/>.</summary>
    public static void PaintCloseGlyph(
        IDrawingContext ctx,
        Rectangle rect,
        Color color,
        ThemeTokens tokens,
        Color? hoverFill = null
    )
    {
        if (hoverFill is { } fill)
            ctx.FillRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, tokens.RadiusSm, fill);

        const int pad = 4;
        float x1 = rect.X + pad;
        float y1 = rect.Y + pad;
        float x2 = rect.X + rect.Width - pad;
        float y2 = rect.Y + rect.Height - pad;
        ctx.DrawLine(x1, y1, x2, y2, color, thickness: 1.5f);
        ctx.DrawLine(x2, y1, x1, y2, color, thickness: 1.5f);
    }

    /// <summary>
    /// Paint the full header content (icon + text + badge + close) for a tab, honouring layout
    /// produced by <see cref="Compute"/>. Skipped automatically when <c>HeaderTemplate</c> is set —
    /// caller remains responsible for checking that. Returns whether the label was cut to fit
    /// (<see cref="TabControl.FitHeader"/>).
    /// </summary>
    public static bool PaintHeaderContent(
        IDrawingContext ctx,
        TabItem item,
        Rectangle tabBounds,
        int horizontalPadding,
        ThemeTokens tokens,
        Color textColor,
        Color iconColor,
        Color closeColor,
        Color badgeFill,
        Color badgeText,
        int fontWeight,
        Color? closeHoverFill = null,
        bool showClose = true
    )
    {
        int badgeTextWidth = 0;
        if (item.Badge is not null && item.BadgeStyle == TabBadgeStyle.Pill)
        {
            var (bw, _) = ThemeRenderer.MeasureText(ctx, item.Badge, tokens.FontSizeSm, tokens.FontWeightBold);
            badgeTextWidth = (int)MathF.Ceiling(bw);
        }

        var parts = Compute(tabBounds, item, horizontalPadding, badgeTextWidth);

        if (item.IsBusy)
            PaintBusy(ctx, parts.IconRect, item.BusyDegrees, iconColor);
        else if (item.CustomIcon is { } painter)
            painter(ctx, parts.IconRect.X, parts.IconRect.Y, parts.IconRect.Width, iconColor);
        else if (item.Icon is { } icon)
            PaintIcon(ctx, icon, parts.IconRect, iconColor);

        bool anyAccessory = parts.HasIcon || parts.HasBadge || parts.HasClose;
        int textHAlign = anyAccessory ? 0 : 1;
        var (label, trimmed) = TabControl.FitHeader(
            item,
            parts.TextRect.Width,
            text => ThemeRenderer.MeasureText(ctx, text, tokens.FontSizeMd, fontWeight, italic: item.IsPreview).Width
        );
        ThemeRenderer.DrawText(
            ctx,
            label,
            textColor,
            parts.TextRect.X,
            parts.TextRect.Y,
            parts.TextRect.Width,
            parts.TextRect.Height,
            tokens.FontSizeMd,
            fontWeight,
            hAlign: textHAlign,
            vAlign: 1,
            trim: true,
            italic: item.IsPreview
        );

        if (parts.HasBadge && item.Badge is not null)
        {
            if (item.BadgeStyle == TabBadgeStyle.Dot)
            {
                ctx.FillEllipse(parts.BadgeRect.X, parts.BadgeRect.Y, parts.BadgeRect.Width, parts.BadgeRect.Height, badgeFill);
            }
            else
            {
                float radius = parts.BadgeRect.Height / 2f;
                ctx.FillRoundedRect(
                    parts.BadgeRect.X,
                    parts.BadgeRect.Y,
                    parts.BadgeRect.Width,
                    parts.BadgeRect.Height,
                    radius,
                    badgeFill
                );
                ThemeRenderer.DrawText(
                    ctx,
                    item.Badge,
                    badgeText,
                    parts.BadgeRect.X,
                    parts.BadgeRect.Y,
                    parts.BadgeRect.Width,
                    parts.BadgeRect.Height,
                    tokens.FontSizeSm,
                    tokens.FontWeightBold,
                    hAlign: 1,
                    vAlign: 1
                );
            }
        }

        // A hidden glyph keeps its slot and hit area, so the label does not shift when hover shows it.
        if (parts.HasClose && showClose)
            PaintCloseGlyph(ctx, parts.CloseRect, closeColor, tokens, closeHoverFill);
        return trimmed;
    }
}

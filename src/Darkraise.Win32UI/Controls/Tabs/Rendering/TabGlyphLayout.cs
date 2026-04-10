namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public static class TabGlyphLayout
{
    public const int IconSize = 16;
    public const int IconGap = 6;
    public const int BadgeHeight = 16;
    public const int BadgeMinWidth = 20;
    public const int BadgeGap = 6;
    public const int CloseSize = 16;
    public const int CloseGap = 6;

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

    /// <summary>
    /// Split a tab header rectangle into icon / text / badge / close sub-rectangles.
    /// Layout is: [padding][icon][gap][text grows][gap][badge][gap][close][padding].
    /// </summary>
    public static HeaderParts Compute(
        Rectangle tabBounds,
        TabItem item,
        int horizontalPadding,
        int measuredBadgeTextWidth)
    {
        int left = tabBounds.X + horizontalPadding;
        int right = tabBounds.X + tabBounds.Width - horizontalPadding;
        int centerY = tabBounds.Y + tabBounds.Height / 2;

        bool hasIcon = item.Icon.HasValue;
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
            closeRect = new Rectangle(right - CloseSize, centerY - CloseSize / 2, CloseSize, CloseSize);
            right -= CloseSize + CloseGap;
        }

        if (hasBadge)
        {
            int badgeWidth = Math.Max(BadgeMinWidth, measuredBadgeTextWidth + 10);
            badgeRect = new Rectangle(right - badgeWidth, centerY - BadgeHeight / 2, badgeWidth, BadgeHeight);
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
    public static void PaintIcon(IDrawingContext ctx, IconKind kind, Rectangle rect, Color color, float strokeThickness = 2f)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null) return;

        float scale = rect.Width / 24f;
        if (scale <= 0f) return;

        var state = ctx.SaveState();
        ctx.Translate(rect.X, rect.Y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, strokeThickness,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    /// <summary>Paint a close "X" glyph inside <paramref name="rect"/>.</summary>
    public static void PaintCloseGlyph(IDrawingContext ctx, Rectangle rect, Color color)
    {
        const int pad = 3;
        float x1 = rect.X + pad;
        float y1 = rect.Y + pad;
        float x2 = rect.X + rect.Width - pad;
        float y2 = rect.Y + rect.Height - pad;
        ctx.DrawLine(x1, y1, x2, y2, color, thickness: 1.5f);
        ctx.DrawLine(x2, y1, x1, y2, color, thickness: 1.5f);
    }
}

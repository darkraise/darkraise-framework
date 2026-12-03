namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared layout + drawing for vertical menu-item lists. Used by both the native
/// popup menus (<see cref="MenuPopup"/>, which drives <see cref="Menu"/> and
/// <see cref="ContextMenu"/>) and the in-tree <see cref="MenuItemsView"/> (which
/// drives <see cref="DropdownMenu"/>), so dropdowns and context menus render
/// identically — same icon area, hover, shortcut column, separators, and sub-arrow.
/// </summary>
internal static class MenuRendering
{
    public const int IconAreaWidth = 28;

    // overlays.md:223-226 menu-row anatomy: "SpacingSm inset" at the row edges and a flexible
    // label-shortcut gap of at least SpacingXl.
    public static int ShortcutPadding => ThemeManager.Current.SpacingXl;
    public static int ItemPaddingH => ThemeManager.Current.SpacingSm;
    public const int SeparatorHeight = 9;
    public const int MinItemWidth = 160;
    public const int HighlightMarginX = 4; // the rounded hover floats this far from each menu edge
    public const int HighlightInsetY = 2; // and this far from the row top/bottom

    private static ThemeTokens Tokens => ThemeManager.Current;

    /// <summary>Row foreground: the variant's base color when enabled (neutral for Default/Custom), subtle when disabled.</summary>
    internal static Color ResolveForeground(MenuItem item, ThemeTokens tokens) =>
        item.IsEnabled ? (item.Variant.Colors(tokens)?.Base ?? tokens.Foreground) : tokens.ForegroundSubtle;

    /// <summary>Highlighted-row fill: the neutral host-relative hover step, tinted 14% toward the
    /// variant color for non-Default items. Both menu paths resolve <paramref name="host"/> to
    /// Overlay (MenuPopup by constructor stamp, DropdownMenu's view through its Popover chain), so
    /// the step lands on Surface3 there — derived now instead of hardcoded.</summary>
    internal static Color MenuRowFill(MenuItem item, ThemeTokens tokens, SurfaceLevel host)
    {
        var accent = item.Variant.Colors(tokens)?.Base;
        var step = tokens.HoverStepFor(host);
        // The step fills are opaque, so a 14% lerp equals compositing the accent at 14% alpha over it (design-system.md §3.4).
        return accent is { } a ? Color.Lerp(step, a, 0.14f) : step;
    }

    /// <summary>Total pixel height of the item rows (the caller adds its own chrome, e.g. a border).</summary>
    public static int ItemsHeight(IReadOnlyList<MenuItem> items)
    {
        int itemHeight = Tokens.ControlHeight;
        int h = 0;
        foreach (var item in items)
            h += item.IsSeparator ? SeparatorHeight : itemHeight;
        return h;
    }

    /// <summary>Width sized to the widest item, clamped up to <see cref="MinItemWidth"/>. Pass a
    /// drawing context when one is available for exact glyph measurement; null falls back to the
    /// windowless DirectWrite path (popups are measured before their HWND exists).</summary>
    public static int ContentWidth(IReadOnlyList<MenuItem> items, IDrawingContext? measureContext)
    {
        int width = MinItemWidth;
        foreach (var item in items)
        {
            if (item.IsSeparator)
                continue;

            var (textW, _) = measureContext is not null
                ? ThemeRenderer.MeasureText(measureContext, item.Text)
                : ThemeRenderer.MeasureText(item.Text);
            int itemWidth = IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH;

            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var (shortW, _) = measureContext is not null
                    ? ThemeRenderer.MeasureText(measureContext, item.ShortcutText, Tokens.FontSizeSm)
                    : ThemeRenderer.MeasureText(item.ShortcutText, Tokens.FontSizeSm);
                itemWidth += ShortcutPadding + (int)shortW;
            }

            if (item.HasChildren)
                itemWidth += 16; // sub-arrow

            width = Math.Max(width, itemWidth + ItemPaddingH);
        }
        return width;
    }

    /// <summary>Item index at local Y <paramref name="y"/> with rows starting at
    /// <paramref name="startY"/>, or -1 over a separator / outside every row.</summary>
    public static int IndexFromY(IReadOnlyList<MenuItem> items, int y, int startY)
    {
        int itemHeight = Tokens.ControlHeight;
        int currentY = startY;
        for (int i = 0; i < items.Count; i++)
        {
            int h = items[i].IsSeparator ? SeparatorHeight : itemHeight;
            if (y >= currentY && y < currentY + h)
                return items[i].IsSeparator ? -1 : i;
            currentY += h;
        }
        return -1;
    }

    /// <summary>
    /// One MenuItem part per row but the separators, keyed by row index. An enabled leaf runs
    /// <paramref name="activate"/>, queued like a click; a disabled row or a submenu parent has no Invoke.
    /// </summary>
    public static IReadOnlyList<Automation.Providers.AutomationFragment> AutomationFragments(
        IReadOnlyList<MenuItem> items,
        Func<int, Layout.Rectangle> bounds,
        Action<int> activate
    )
    {
        var fragments = new List<Automation.Providers.AutomationFragment>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.IsSeparator)
                continue;
            int index = i;
            bool invokable = item.IsEnabled && !item.HasChildren;
            fragments.Add(
                new Automation.Providers.AutomationFragment(
                    i,
                    Automation.Providers.UiaProviderIds.MenuItemControlType,
                    item.Text,
                    bounds(i),
                    invokable ? Automation.Providers.AutomationPatterns.Invoke : Automation.Providers.AutomationPatterns.None,
                    invokable ? () => activate(index) : null,
                    IsSelected: null,
                    Select: null
                )
            );
        }
        return fragments;
    }

    /// <summary>Top Y of the row at <paramref name="index"/> with rows starting at <paramref name="startY"/>.</summary>
    public static int ItemTop(IReadOnlyList<MenuItem> items, int index, int startY)
    {
        int itemHeight = Tokens.ControlHeight;
        int y = startY;
        for (int i = 0; i < index && i < items.Count; i++)
            y += items[i].IsSeparator ? SeparatorHeight : itemHeight;
        return y;
    }

    /// <summary>The glyph a row paints in its icon column: a check mark wins over the row's own icon.</summary>
    internal static IconKind? RowIcon(MenuItem item) => item.IsChecked ? IconKind.Check : item.Icon;

    /// <summary>Paint the item rows from row <paramref name="firstIndex"/>, whose top is at <paramref name="startY"/>,
    /// within a list <paramref name="width"/> wide. <paramref name="highlightedIndex"/> draws the hover fill.
    /// Rows whose vertical span falls entirely outside [<paramref name="clipTop"/>,
    /// <paramref name="clipBottom"/>] are skipped — this windows a scrolled list so a huge menu
    /// only draws its visible rows (the caller still clips; this avoids the off-screen draw work). A caller that
    /// knows the first visible row passes it as <paramref name="firstIndex"/>, so the rows above it are not walked.</summary>
    public static void Paint(
        IDrawingContext ctx,
        IReadOnlyList<MenuItem> items,
        int width,
        int startY,
        int highlightedIndex,
        SurfaceLevel host,
        int clipTop = int.MinValue,
        int clipBottom = int.MaxValue,
        int firstIndex = 0
    )
    {
        int itemHeight = Tokens.ControlHeight;
        int y = startY;
        for (int i = Math.Max(0, firstIndex); i < items.Count; i++)
        {
            var item = items[i];
            int rowH = item.IsSeparator ? SeparatorHeight : itemHeight;

            // Window: y only increases, so once a row starts at/below the viewport bottom every
            // later row is too — stop scanning (O(visible), not O(all-items)). Rows fully above the
            // top are skipped. Unwindowed callers pass int.MaxValue/MinValue, so this never trips.
            if (y >= clipBottom)
                break;
            if (y + rowH <= clipTop)
            {
                y += rowH;
                continue;
            }

            if (item.IsSeparator)
            {
                int sepY = y + SeparatorHeight / 2;
                // Same call the Divider control makes, so a separator and a Divider dropped into the
                // same menu are indistinguishable.
                ThemeRenderer.DrawDivider(ctx, ItemPaddingH, sepY, width - ItemPaddingH, sepY);
                y += SeparatorHeight;
                continue;
            }

            bool isHighlighted = i == highlightedIndex;
            var fgColor = ResolveForeground(item, Tokens);

            // Hover/highlight: an inset, rounded, non-accent fill one step above the host (Surface3
            // on the SurfaceOverlay menus, §3.1) — not a full-width accent bar.
            if (isHighlighted && item.IsEnabled)
                ctx.FillRoundedRect(
                    HighlightMarginX,
                    y + HighlightInsetY,
                    width - HighlightMarginX * 2,
                    itemHeight - HighlightInsetY * 2,
                    Tokens.RadiusSm,
                    MenuRowFill(item, Tokens, host)
                );

            if (!item.IsChecked && item.CustomIcon is { } custom)
            {
                var (ix, iy) = IconSlot(4, y, itemHeight);
                custom(ctx, ix, iy, ItemIconSize, fgColor);
            }
            else if (RowIcon(item) is { } icon)
            {
                var pathData = IconData.GetPathData(icon);
                if (pathData is not null)
                    DrawIcon(ctx, pathData, 4, y, itemHeight, fgColor);
            }

            ThemeRenderer.DrawText(
                ctx,
                item.Text,
                fgColor,
                IconAreaWidth + ItemPaddingH,
                y,
                width - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0),
                itemHeight,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );

            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var shortcutColor = item.IsEnabled ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle;
                ThemeRenderer.DrawText(
                    ctx,
                    item.ShortcutText,
                    shortcutColor,
                    IconAreaWidth + ItemPaddingH,
                    y,
                    width - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0),
                    itemHeight,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightNormal,
                    hAlign: 2,
                    vAlign: 1
                ); // right-aligned
            }

            if (item.HasChildren)
            {
                const float arrowSize = 14f;
                float arrowCy = y + itemHeight / 2f;
                IconPainter.Stroke(
                    ctx,
                    IconKind.ChevronRight,
                    width - 12 - arrowSize / 2f,
                    arrowCy - arrowSize / 2f,
                    arrowSize,
                    fgColor
                );
            }

            y += itemHeight;
        }
    }

    private const float ItemIconSize = 16f; // the Lucide glyph's edge inside the 28px icon column

    private static (float X, float Y) IconSlot(int x, int y, int itemHeight) =>
        (x + (IconAreaWidth - ItemIconSize) / 2f, y + (itemHeight - ItemIconSize) / 2f);

    private static void DrawIcon(IDrawingContext ctx, string pathData, int x, int y, int itemHeight, Color color)
    {
        var (ix, iy) = IconSlot(x, y, itemHeight);
        float scale = ItemIconSize / 24f;

        var state = ctx.SaveState();
        ctx.Translate(ix, iy);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            IconPainter.DeviceStroke(IconPainter.DefaultStrokeWidth, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }
}

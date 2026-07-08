namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Draws a static (non-animated) checkbox glyph — a rounded box with a checkmark or
/// indeterminate dash — matching the <see cref="Controls.CheckBox"/> visual style. Shared by
/// controls that render many checkboxes per frame (e.g. <see cref="Controls.TreeView"/>), where
/// per-box check animation would need per-item state.
/// </summary>
internal static class CheckGlyphPainter
{
    /// <summary>
    /// Paint a checkbox glyph whose top-left corner is at (<paramref name="x"/>, <paramref name="y"/>).
    /// </summary>
    public static void Paint(
        IDrawingContext ctx,
        float x,
        float y,
        float size,
        bool isChecked,
        bool isIndeterminate,
        ThemeTokens tokens,
        bool enabled = true,
        bool hovered = false
    )
    {
        float radius = tokens.RadiusSm;

        if (!enabled)
        {
            ctx.FillRoundedRectWithBorder(x, y, size, size, radius, tokens.Surface2, tokens.Border);
            float disabledScale = size / 18f;
            if (isIndeterminate)
                DrawDash(ctx, x, y, disabledScale, tokens.ForegroundSubtle);
            else if (isChecked)
                DrawCheckmark(ctx, x, y, disabledScale, tokens.ForegroundSubtle);
            return;
        }

        if (!isChecked && !isIndeterminate)
        {
            var fill = hovered ? tokens.Surface3 : tokens.Surface1;
            var border = hovered ? tokens.BorderHover : tokens.Border;
            ctx.FillRoundedRectWithBorder(x, y, size, size, radius, fill, border);
            return;
        }

        var checkedFill = hovered ? tokens.Primary.Hover : tokens.Primary.Base;
        ctx.FillRoundedRect(x, y, size, size, radius, checkedFill);

        var mark = tokens.Primary.Foreground;
        float scale = size / 18f;
        if (isIndeterminate)
            DrawDash(ctx, x, y, scale, mark);
        else
            DrawCheckmark(ctx, x, y, scale, mark);
    }

    private static void DrawCheckmark(IDrawingContext ctx, float x, float y, float scale, Color color)
    {
        ctx.DrawLine(x + 4 * scale, y + 9 * scale, x + 7 * scale, y + 12 * scale, color, 2f);
        ctx.DrawLine(x + 7 * scale, y + 12 * scale, x + 13 * scale, y + 6 * scale, color, 2f);
    }

    private static void DrawDash(IDrawingContext ctx, float x, float y, float scale, Color color)
    {
        ctx.DrawLine(x + 5 * scale, y + 9 * scale, x + 13 * scale, y + 9 * scale, color, 2f);
    }
}

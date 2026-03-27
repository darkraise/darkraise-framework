namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Draws themed UI primitives using current <see cref="ThemeTokens"/>.
/// Controls call ThemeRenderer methods instead of GdiPlusRenderer directly.
/// </summary>
public sealed class ThemeRenderer
{
    public static ThemeRenderer Instance { get; } = new();

    private ThemeTokens Tokens => ThemeManager.Current;

    // ── Surface drawing ──

    public void DrawSurface(IntPtr graphics, float x, float y, float w, float h,
        Color background, Color? border = null, float? radius = null)
    {
        var r = radius ?? Tokens.RadiusMd;
        GdiPlusRenderer.FillRoundedRect(graphics, x, y, w, h, r, background);
        if (border.HasValue)
            GdiPlusRenderer.DrawRoundedRect(graphics, x, y, w, h, r, border.Value);
    }

    // ── Text ──

    public void DrawText(IntPtr graphics, string text, Color color, float x, float y, float w, float h,
        float? fontSize = null, int fontWeight = 0, int hAlign = 0, int vAlign = 0)
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = fontWeight >= 600 ? 1 : 0;
        GdiPlusRenderer.DrawText(graphics, text, Tokens.FontFamily, size, style, color, x, y, w, h, hAlign, vAlign);
    }

    public (float Width, float Height) MeasureText(IntPtr graphics, string text,
        float? fontSize = null, int fontWeight = 0, float maxWidth = 10000f)
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = fontWeight >= 600 ? 1 : 0;
        return GdiPlusRenderer.MeasureText(graphics, text, Tokens.FontFamily, size, style, maxWidth);
    }

    // ── Dividers ──

    public void DrawDivider(IntPtr graphics, float x1, float y1, float x2, float y2) =>
        GdiPlusRenderer.DrawLine(graphics, x1, y1, x2, y2, Tokens.Border);
}

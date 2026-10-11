namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Draws themed UI primitives using current <see cref="ThemeTokens"/>.
/// </summary>
public static class ThemeRenderer
{
    private static ThemeTokens Tokens => ThemeManager.Current;

    // ── Surface drawing ──

    /// <summary>Fills a rounded surface and, when a border colour is given, strokes it.</summary>
    public static void DrawSurface(
        IDrawingContext ctx,
        float x,
        float y,
        float w,
        float h,
        Color background,
        Color? border = null,
        float? radius = null
    )
    {
        var r = radius ?? Tokens.RadiusMd;
        ctx.FillRoundedRect(x, y, w, h, r, background);
        if (border.HasValue)
            ctx.DrawRoundedRect(x, y, w, h, r, border.Value);
    }

    // ── Text ──

    /// <summary>The <c>fontStyle</c> bitfield every text call below passes down: bit 0 bold, bit 1
    /// italic. Weight is a threshold rather than a scale because the renderer offers one bold face,
    /// not a variable axis.</summary>
    private static int FontStyle(int fontWeight, bool italic) => (fontWeight >= 600 ? 1 : 0) | (italic ? 2 : 0);

    /// <summary>Draws text in the theme's font.</summary>
    public static void DrawText(
        IDrawingContext ctx,
        string text,
        Color color,
        float x,
        float y,
        float w,
        float h,
        float? fontSize = null,
        int fontWeight = 0,
        int hAlign = 0,
        int vAlign = 0,
        bool wordWrap = false,
        bool trim = false,
        bool italic = false
    )
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = FontStyle(fontWeight, italic);
        ctx.DrawText(text, Tokens.FontFamily, size, style, color, x, y, w, h, hAlign, vAlign, wordWrap, trim);
    }

    /// <summary>Measure text using the active <see cref="IDrawingContext"/>.</summary>
    public static (float Width, float Height) MeasureText(
        IDrawingContext ctx,
        string text,
        float? fontSize = null,
        int fontWeight = 0,
        float maxWidth = 10000f,
        bool wordWrap = false,
        bool italic = false
    )
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = FontStyle(fontWeight, italic);
        return ctx.MeasureText(text, Tokens.FontFamily, size, style, maxWidth, wordWrap);
    }

    /// <summary>
    /// Measure text without an active render target using DirectWrite directly.
    /// Use this overload for hit-testing and layout calculations outside the paint pass.
    /// </summary>
    public static (float Width, float Height) MeasureText(
        string text,
        float? fontSize = null,
        int fontWeight = 0,
        float maxWidth = 10000f,
        bool wordWrap = false,
        bool italic = false
    )
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = FontStyle(fontWeight, italic);
        return DWriteTextMeasurer.Instance.MeasureText(text, Tokens.FontFamily, size, style, maxWidth, wordWrap);
    }

    /// <summary>
    /// Measure text in an explicit font family without an active render target.
    /// Controls that draw with a non-theme family (e.g. a monospace keycap) must
    /// measure with that same family, otherwise the proportional UI font
    /// under-measures the wider glyphs and the draw clips on the trailing edge.
    /// </summary>
    public static (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontWeight = 0,
        float maxWidth = 10000f,
        bool wordWrap = false,
        bool italic = false
    )
    {
        var style = FontStyle(fontWeight, italic);
        return DWriteTextMeasurer.Instance.MeasureText(text, fontFamily, fontSize, style, maxWidth, wordWrap);
    }

    /// <summary>
    /// Map a horizontal pixel offset to a character index in O(1) via DirectWrite.
    /// Drop-in replacement for per-character substring measurement loops.
    /// </summary>
    public static int HitTestPoint(
        string text,
        float pointX,
        float pointY = 0f,
        float? fontSize = null,
        int fontWeight = 0,
        float maxWidth = 10000f,
        bool wordWrap = false
    )
    {
        var size = fontSize ?? Tokens.FontSizeMd;
        var style = fontWeight >= 600 ? 1 : 0;
        return DWriteTextMeasurer.Instance.HitTestPoint(text, Tokens.FontFamily, size, style, pointX, pointY, maxWidth, wordWrap);
    }

    // ── Dividers ──

    // Every structural hairline in the framework routes here so the colour recipe and the pixel snap
    // below live in exactly one place. Callers pass the geometric centre of the divider and do NOT
    // pre-snap.
    //
    // One colour on every surface, overlays included. Border measures below §10's 2:1 hairline floor
    // against SurfaceOverlay (1.18:1 at worst, Olive/Light), and dividers on menus and popovers used to
    // escalate to ForegroundSubtle to clear it — but that token is text-grade (up to 3.70:1 there) and
    // read as a heavy rule next to the Border hairline every other surface uses. Matching the rest of
    // the framework was chosen over the contrast floor: a divider is decorative, and the inconsistency
    // was the more visible defect.
    /// <summary>Draws a one-pixel divider in the theme's border colour; a horizontal or vertical one is snapped to a pixel centre.</summary>
    public static void DrawDivider(IDrawingContext ctx, float x1, float y1, float x2, float y2)
    {
        var color = Tokens.Border;

        // A 1px D2D stroke is centred on its coordinate, so an integer axis value splits the line
        // across two pixel rows at half coverage each and reads as a soft 2px rule. Snapping the
        // constant axis to a pixel centre keeps it a single crisp row. Only exact horizontals and
        // verticals can be snapped; a diagonal is left alone.
        if (y1 == y2)
            y1 = y2 = SnapToPixelCentre(y1);
        else if (x1 == x2)
            x1 = x2 = SnapToPixelCentre(x1);

        ctx.DrawLine(x1, y1, x2, y2, color);
    }

    /// <summary>
    /// Moves a hairline's constant axis onto the nearest pixel centre. Logical units only — at
    /// fractional display scaling the device grid no longer coincides with the logical one, so
    /// this is a 100%-scale guarantee, not a universal one.
    /// <para>Public because not every hairline can go through <see cref="DrawDivider"/>: one that
    /// picks its own colour still needs the same snap, and without it a 1px stroke on an integer
    /// axis splits across two pixel rows and reads as a soft 2px rule.</para>
    /// </summary>
    public static float SnapToPixelCentre(float v) => MathF.Floor(v) + 0.5f;
}

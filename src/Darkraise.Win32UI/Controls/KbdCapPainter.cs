namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The keycap recipe (status.md, Kbd anatomy) for controls that draw caps themselves: a Surface3 cap
/// with a BorderHover outline, a BorderSubtle hairline along the inside bottom edge as its depth cue
/// (never a shadow), and monospace text.
/// </summary>
internal static class KbdCapPainter
{
    /// <summary>The cap text size for a size step.</summary>
    internal static float FontSize(Kbd.KbdSize size) =>
        size switch
        {
            Kbd.KbdSize.Sm => ThemeManager.Current.FontSizeCaption,
            Kbd.KbdSize.Md => ThemeManager.Current.FontSizeSmall,
            Kbd.KbdSize.Lg => ThemeManager.Current.FontSizeBody,
            _ => ThemeManager.Current.FontSizeSmall,
        };

    /// <summary>The horizontal and vertical padding between the cap edge and its text for a size step.</summary>
    internal static (int X, int Y) Padding(Kbd.KbdSize size) =>
        size switch
        {
            Kbd.KbdSize.Sm => (4, 1),
            Kbd.KbdSize.Md => (6, 2),
            Kbd.KbdSize.Lg => (8, 3),
            _ => (6, 2),
        };

    /// <summary>
    /// The cap's natural size. Measured with the monospace family and bold weight the cap paints with;
    /// the proportional UI font would under-measure the wider monospace glyphs and clip the text.
    /// </summary>
    internal static Size Measure(string text, Kbd.KbdSize size)
    {
        var fontSize = FontSize(size);
        var (padX, padY) = Padding(size);
        if (string.IsNullOrEmpty(text))
            return new Size(padX * 2, (int)fontSize + padY * 2);
        var (tw, th) = ThemeRenderer.MeasureText(
            text,
            ThemeTokens.FontFamilyMono,
            fontSize,
            fontWeight: ThemeManager.Current.FontWeightBold
        );
        return new Size((int)Math.Ceiling(tw) + padX * 2, (int)Math.Ceiling(th) + padY * 2);
    }

    /// <summary>Draws the cap text centred in the given area, in the monospace family.</summary>
    internal static void PaintText(
        IDrawingContext ctx,
        string text,
        Kbd.KbdSize size,
        Color color,
        float x,
        float y,
        float w,
        float h
    ) => ctx.DrawText(text, ThemeTokens.FontFamilyMono, FontSize(size), fontStyle: 1, color, x, y, w, h, hAlign: 1, vAlign: 1);

    /// <summary>The 1px hairline just inside the bottom border, inset by RadiusSm to clear the corner arcs.</summary>
    internal static void PaintHairline(IDrawingContext ctx, float x, float y, float w, float h)
    {
        var tokens = ThemeManager.Current;
        float line = y + h - 1.5f;
        ctx.DrawLine(x + tokens.RadiusSm, line, x + w - tokens.RadiusSm, line, tokens.BorderSubtle, 1f);
    }

    /// <summary>
    /// Paints a whole cap: fill, outline, hairline and text. The text uses Foreground unless a colour is given.
    /// </summary>
    internal static void PaintCap(
        IDrawingContext ctx,
        string text,
        Kbd.KbdSize size,
        float x,
        float y,
        float w,
        float h,
        Color? textColor = null
    )
    {
        var tokens = ThemeManager.Current;
        ctx.FillRoundedRect(x, y, w, h, tokens.RadiusSm, tokens.Surface3);
        ctx.DrawRoundedRect(x + 0.5f, y + 0.5f, w - 1f, h - 1f, tokens.RadiusSm, tokens.BorderHover, 1f);
        PaintHairline(ctx, x, y, w, h);
        PaintText(ctx, text, size, textColor ?? tokens.Foreground, x, y, w, h);
    }
}

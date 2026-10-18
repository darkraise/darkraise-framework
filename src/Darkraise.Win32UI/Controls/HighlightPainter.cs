namespace Darkraise.Win32UI.Controls;

using Darkraise.Text.Matching;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Paints text with matched runs set apart by an accent colour on a HighlightFill pill. Each run is
/// drawn once, left to right, and measured with the drawing context that draws it: drawing the full
/// text and overlaying the match instead misaligns the two (an isolated substring measurement never
/// matches its advance inside the full-string layout), so the offset glyphs ghost and read as a
/// different font.
/// </summary>
internal static class HighlightPainter
{
    internal static void Paint(
        IDrawingContext ctx,
        string text,
        IReadOnlyList<MatchSpan> spans,
        Rectangle area,
        Color textColor,
        Color matchColor,
        float fontSize
    )
    {
        if (string.IsNullOrEmpty(text))
            return;

        float x = area.X;
        int cursor = 0;
        foreach (var span in spans)
        {
            int start = Math.Clamp(span.Start, cursor, text.Length);
            int stop = Math.Clamp(span.Start + span.Length, start, text.Length);
            if (start > cursor)
            {
                var plain = text[cursor..start];
                DrawRun(ctx, plain, textColor, x, area, fontSize);
                x += ThemeRenderer.MeasureText(ctx, plain, fontSize).Width;
            }
            if (stop > start)
            {
                var match = text[start..stop];
                var (matchW, matchH) = ThemeRenderer.MeasureText(ctx, match, fontSize);
                float midY = area.Y + (area.Height - matchH) / 2f;
                var tokens = ThemeManager.Current;
                ctx.FillRoundedRect(x - 2, midY, matchW + 4, matchH, tokens.RadiusSm, tokens.HighlightFill);
                DrawRun(ctx, match, matchColor, x, area, fontSize);
                x += matchW;
            }
            cursor = stop;
        }
        if (cursor < text.Length)
            DrawRun(ctx, text[cursor..], textColor, x, area, fontSize);
    }

    private static void DrawRun(IDrawingContext ctx, string run, Color color, float x, Rectangle area, float fontSize)
    {
        float w = area.X + area.Width - x;
        if (w <= 0)
            return;
        ctx.DrawText(
            run,
            ThemeManager.Current.FontFamily,
            fontSize,
            fontStyle: 0,
            color,
            x,
            area.Y,
            w,
            area.Height,
            hAlign: 0,
            vAlign: 1
        );
    }
}

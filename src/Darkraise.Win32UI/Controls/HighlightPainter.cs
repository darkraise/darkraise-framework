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
        float fontSize,
        Color? matchFill = null
    )
    {
        if (string.IsNullOrEmpty(text))
            return;

        float x = area.X;
        float right = area.X + area.Width;
        int cursor = 0;
        foreach (var span in Merge(spans))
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
                if (x < right)
                {
                    float midY = area.Y + (area.Height - matchH) / 2f;
                    var tokens = ThemeManager.Current;
                    float pillRight = MathF.Min(right, x + matchW + 2);
                    ctx.FillRoundedRect(
                        x - 2,
                        midY,
                        pillRight - (x - 2),
                        matchH,
                        tokens.RadiusSm,
                        matchFill ?? tokens.HighlightFill
                    );
                }
                DrawRun(ctx, match, matchColor, x, area, fontSize);
                x += matchW;
            }
            cursor = stop;
        }
        if (cursor < text.Length)
            DrawRun(ctx, text[cursor..], textColor, x, area, fontSize);
    }

    /// <summary>The spans in text order with overlapping and touching ones joined, so each run gets one pill.</summary>
    private static List<MatchSpan> Merge(IReadOnlyList<MatchSpan> spans)
    {
        var merged = new List<MatchSpan>(spans.Count);
        foreach (var span in spans.Where(s => s.Length > 0).OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && span.Start <= merged[^1].Start + merged[^1].Length)
            {
                var last = merged[^1];
                int end = Math.Max(last.Start + last.Length, span.Start + span.Length);
                merged[^1] = new MatchSpan(last.Start, end - last.Start);
            }
            else
            {
                merged.Add(span);
            }
        }
        return merged;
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

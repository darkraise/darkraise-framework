using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Web.Fonts;

/// <summary>Shapes runs of text, alone or as in their paragraph, and says where their characters and glyphs stand.</summary>
internal static class ShapedText
{
    /// <summary>The runs of a text as they lie from left to right, with the places of its clusters in it.</summary>
    /// <param name="text">The text, <see cref="WithoutControls">without controls</see>.</param>
    /// <param name="styles">The parts of it by their fonts, each with one alone.</param>
    /// <param name="fonts">Those fonts.</param>
    /// <param name="context">The run's direction and surroundings; null for a paragraph from left to right of its own.</param>
    /// <param name="size">The size of the letters.</param>
    /// <param name="language">The text's language.</param>
    /// <param name="cancellationToken">Stops the shaping.</param>
    internal static IEnumerable<(GlyphRun Run, ShapedFont Font)> Shape(
        string text,
        IReadOnlyList<TextStyleRun> styles,
        IReadOnlyDictionary<ShapingFont, ShapedFont> fonts,
        TextRunContext? context,
        float size,
        string? language,
        CancellationToken cancellationToken
    )
    {
        if (context is { IsUpright: true })
            return ShapeUpright(text, styles, fonts, size, language, cancellationToken);
        if (context is not null)
            return ShapeWithin(text, styles, context, cancellationToken).Select(run => (run, fonts[run.Font]));
        return TextBlock
            .Create(text, styles, BidiDirection.LeftToRight, cancellationToken)
            .BreakLines(float.MaxValue, LineOverflow.Overflow, cancellationToken)
            .SelectMany(line => line.Runs)
            .Select(run => (run.Run, fonts[run.Run.Font]));
    }

    // The runs of letters that stand one below the other, each letter in its form for vertical text. As in Chrome, one of a font
    // that does not say how high its letters are takes the height of a line, in whole pixels.
    private static IEnumerable<(GlyphRun Run, ShapedFont Font)> ShapeUpright(
        string text,
        IReadOnlyList<TextStyleRun> styles,
        IReadOnlyDictionary<ShapingFont, ShapedFont> fonts,
        float size,
        string? language,
        CancellationToken cancellationToken
    )
    {
        var scripts = new List<ScriptRun>();
        foreach (ScriptRun script in ScriptRuns.Enumerate(text, cancellationToken))
            scripts.Add(script);
        ShapingBudget budget = ShapingBudget.For(fonts.Keys, text, cancellationToken);
        int next = 0;
        foreach (TextStyleRun style in styles)
        {
            ShapedFont font = fonts[style.Fonts.Fonts[0]];
            budget.MetricsFor(font.Shaping).UprightLine = font.GetLine(size);
            int end = style.Start + style.Length;
            var runs = new List<GlyphRun>();
            for (int start = style.Start; start < end; )
            {
                while (scripts[next].End <= start)
                    next++;
                int stop = Math.Min(end, scripts[next].End);
                runs.Add(
                    TextShaper.ShapeWithin(
                        font.Shaping,
                        text,
                        new TextRange(0, text.Length),
                        start,
                        stop - start,
                        new ShapingOptions
                        {
                            Direction = ShapingDirection.TopToBottom,
                            Script = scripts[next].Script,
                            Language = language,
                        },
                        style.Features,
                        budget,
                        cancellationToken
                    )
                );
                start = stop;
            }

            // In one run again: who reads a PDF file does not see from single letters, as Japanese text with its scripts has
            // them, that they run down the page.
            yield return (
                runs is [var only]
                    ? only
                    : new GlyphRun(
                        font.Shaping,
                        ShapingDirection.TopToBottom,
                        runs[0].Script,
                        style.Start,
                        style.Length,
                        [.. runs.SelectMany(run => run.Glyphs.ToArray())]
                    ),
                font
            );
        }
    }

    // The runs of a text of one direction among the characters around it. A character that ends a line for the shaper ends none
    // here: what is behind it stands on the side the text goes on to.
    private static IEnumerable<GlyphRun> ShapeWithin(
        string text,
        IReadOnlyList<TextStyleRun> styles,
        TextRunContext context,
        CancellationToken cancellationToken
    )
    {
        int first = context.Before.Length;
        TextBlock block = TextBlock.CreateAtLevel(
            context.Before + text + context.After,
            new TextRange(first, text.Length),
            [.. styles.Select(style => style with { Start = first + style.Start })],
            context.IsRightToLeft ? (byte)1 : (byte)0,
            cancellationToken
        );
        IEnumerable<TextLine> lines = block.BreakLines(float.MaxValue, LineOverflow.Overflow, cancellationToken);
        return (context.IsRightToLeft ? lines.Reverse() : lines)
            .SelectMany(line => line.Runs)
            .Select(line =>
            {
                GlyphRun run = line.Run;
                ShapedGlyph[] glyphs = run.Glyphs.ToArray();
                foreach (ref ShapedGlyph glyph in glyphs.AsSpan())
                    glyph = glyph with { Cluster = glyph.Cluster - first };
                return new GlyphRun(run.Font, run.Direction, run.Script, run.Start - first, run.Length, glyphs);
            });
    }

    /// <summary>The offsets of a text's units and its width; the controls in it are those <see cref="WithoutControls"/> left out.</summary>
    internal static void Measure(
        IEnumerable<(GlyphRun Run, ShapedFont Font)> runs,
        float size,
        ReadOnlySpan<char> text,
        Span<float> carets
    )
    {
        // First how far each cluster advances, at its first unit; then where each unit starts. A unit inside a cluster has the
        // cluster's start.
        carets.Fill(float.NaN);
        foreach ((GlyphRun run, _) in runs)
        {
            bool isDown = run.Direction == ShapingDirection.TopToBottom;
            // As in Chrome, in whole hundredths of a pixel: a column of 28em holds 28 letters at a size of 14pt too.
            float used = isDown && run.Font.Face.HasVerticalMetrics ? MathF.Floor(size * 100) / 100 : size;
            float scale = used / run.Font.Face.UnitsPerEm;
            foreach (ShapedGlyph glyph in run.Glyphs.Span)
                carets[glyph.Cluster] =
                    (float.IsNaN(carets[glyph.Cluster]) ? 0 : carets[glyph.Cluster])
                    + (isDown ? -glyph.YAdvance : glyph.XAdvance) * scale;
        }

        double x = 0,
            start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            float advance = carets[i];
            if (!float.IsNaN(advance))
            {
                start = x;
                x += advance;
            }
            else if (text[i] < ' ')
            {
                // Without a glyph of its own it is in the cluster of what is before it, whose room is not its own.
                start = x;
            }

            carets[i] = (float)start;
        }

        carets[text.Length] = (float)x;
    }

    /// <summary>
    /// The glyphs of runs from left to right, each cluster as wide as the layout made its characters. What that adds is to
    /// the right of the cluster, as in Chrome, in a run from right to left too. Upright letters follow each other downwards, on a
    /// line of their own <paramref name="across"/> below the baseline, and what the layout adds is below them.
    /// </summary>
    internal static IReadOnlyList<PlacedRun> Place(
        IEnumerable<(GlyphRun Run, ShapedFont Font)> runs,
        float size,
        IReadOnlyList<float> advances,
        double across = 0
    )
    {
        var placed = new List<PlacedRun>();
        double x = 0;
        foreach ((GlyphRun run, ShapedFont used) in runs)
        {
            double scale = size / used.UnitsPerEm;
            ShapedGlyph[] glyphs = run.Glyphs.ToArray();
            bool isDown = run.Direction == ShapingDirection.TopToBottom;
            double left = x;
            // The ends of the clusters, in the order of the text.
            int[] starts = [.. glyphs.Select(glyph => glyph.Cluster).Distinct().Order(), run.Start + run.Length];
            for (int i = 0; i < glyphs.Length; )
            {
                int cluster = glyphs[i].Cluster,
                    next = i;
                double shaped = 0;
                for (; next < glyphs.Length && glyphs[next].Cluster == cluster; next++)
                    shaped += isDown ? -glyphs[next].YAdvance : glyphs[next].XAdvance;
                double wanted = 0;
                for (int unit = cluster; unit < starts[Array.BinarySearch(starts, cluster) + 1]; unit++)
                    wanted += advances[unit];
                x += wanted;
                ShapedGlyph last = glyphs[next - 1];
                glyphs[next - 1] = isDown
                    ? last with
                    {
                        YAdvance = (float)(last.YAdvance - wanted / scale + shaped),
                    }
                    : last with
                    {
                        XAdvance = (float)(last.XAdvance + wanted / scale - shaped),
                    };
                i = next;
            }

            placed.Add(
                new PlacedRun(
                    new GlyphRun(run.Font, run.Direction, run.Script, run.Start, run.Length, glyphs),
                    used,
                    left,
                    size,
                    across
                )
            );
        }

        return placed;
    }

    internal static void WriteOutline(PlacedRun placed, IGlyphOutlineSink sink, CancellationToken cancellationToken)
    {
        double scale = placed.Size / placed.Font.UnitsPerEm,
            x = placed.X;
        bool isDown = placed.Run.Direction == ShapingDirection.TopToBottom;
        foreach (ShapedGlyph glyph in placed.Run.Glyphs.Span)
        {
            WriteOutline(
                placed.Font.Painter.GetOutline(glyph.GlyphId, cancellationToken),
                isDown
                    ? new Matrix3x2D(
                        0,
                        placed.Size,
                        -placed.Size,
                        0,
                        x - glyph.YOffset * scale,
                        placed.Across - glyph.XOffset * scale
                    )
                    : new Matrix3x2D(placed.Size, 0, 0, placed.Size, x + glyph.XOffset * scale, -glyph.YOffset * scale),
                sink
            );
            x += (isDown ? -glyph.YAdvance : glyph.XAdvance) * scale;
        }
    }

    internal static void WriteOutline(GraphicsPath path, Matrix3x2D place, IGlyphOutlineSink sink)
    {
        ReadOnlySpan<PointD> points = path.Points;
        int at = 0;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move:
                    (float mx, float my) = Next(points);
                    sink.MoveTo(mx, my);
                    break;
                case PathVerb.Line:
                    (float lx, float ly) = Next(points);
                    sink.LineTo(lx, ly);
                    break;
                case PathVerb.Quadratic:
                    (float qx, float qy) = Next(points);
                    (float qex, float qey) = Next(points);
                    sink.QuadraticTo(qx, qy, qex, qey);
                    break;
                case PathVerb.Cubic:
                    (float ax, float ay) = Next(points);
                    (float bx, float by) = Next(points);
                    (float ex, float ey) = Next(points);
                    sink.CubicTo(ax, ay, bx, by, ex, ey);
                    break;
                case PathVerb.Close:
                    sink.Close();
                    break;
            }
        }

        (float X, float Y) Next(ReadOnlySpan<PointD> all)
        {
            PointD point = place.Transform(all[at++]);
            return ((float)point.X, (float)point.Y);
        }
    }

    /// <summary>A tab or a line's end in a text takes no room of its own: the layout gives it what it has.</summary>
    internal static string WithoutControls(string text) =>
        text.AsSpan().IndexOfAnyInRange('\0', '\u001F') < 0
            ? text
            : string.Create(
                text.Length,
                text,
                static (span, from) =>
                {
                    for (int i = 0; i < span.Length; i++)
                        span[i] = from[i] < ' ' ? '\u200B' : from[i];
                }
            );
}

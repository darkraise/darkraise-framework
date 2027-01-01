using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Web.Fonts;

/// <summary>Where the characters and the glyphs of shaped text stand.</summary>
internal static class ShapedText
{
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
            float scale = size / run.Font.Face.UnitsPerEm;
            foreach (ShapedGlyph glyph in run.Glyphs.Span)
                carets[glyph.Cluster] = (float.IsNaN(carets[glyph.Cluster]) ? 0 : carets[glyph.Cluster]) + glyph.XAdvance * scale;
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

    /// <summary>The glyphs of runs from left to right, each cluster as wide as the layout made its characters.</summary>
    internal static IReadOnlyList<PlacedRun> Place(
        IEnumerable<(GlyphRun Run, ShapedFont Font)> runs,
        float size,
        IReadOnlyList<float> advances
    )
    {
        var placed = new List<PlacedRun>();
        double x = 0;
        foreach ((GlyphRun run, ShapedFont used) in runs)
        {
            double scale = size / used.UnitsPerEm;
            ShapedGlyph[] glyphs = run.Glyphs.ToArray();
            double left = x;
            // The ends of the clusters, in the order of the text.
            int[] starts = [.. glyphs.Select(glyph => glyph.Cluster).Distinct().Order(), run.Start + run.Length];
            for (int i = 0; i < glyphs.Length; )
            {
                int cluster = glyphs[i].Cluster,
                    next = i;
                double shaped = 0;
                for (; next < glyphs.Length && glyphs[next].Cluster == cluster; next++)
                    shaped += glyphs[next].XAdvance;
                double wanted = 0;
                for (int unit = cluster; unit < starts[Array.BinarySearch(starts, cluster) + 1]; unit++)
                    wanted += advances[unit];
                x += wanted;
                glyphs[next - 1] = glyphs[next - 1] with
                {
                    XAdvance = (float)(glyphs[next - 1].XAdvance + wanted / scale - shaped),
                };
                i = next;
            }

            placed.Add(
                new PlacedRun(new GlyphRun(run.Font, run.Direction, run.Script, run.Start, run.Length, glyphs), used, left, size)
            );
        }

        return placed;
    }

    internal static void WriteOutline(PlacedRun placed, IGlyphOutlineSink sink, CancellationToken cancellationToken)
    {
        double scale = placed.Size / placed.Font.UnitsPerEm,
            x = placed.X;
        foreach (ShapedGlyph glyph in placed.Run.Glyphs.Span)
        {
            WriteOutline(
                placed.Font.Painter.GetOutline(glyph.GlyphId, cancellationToken),
                new Matrix3x2D(placed.Size, 0, 0, placed.Size, x + glyph.XOffset * scale, -glyph.YOffset * scale),
                sink
            );
            x += glyph.XAdvance * scale;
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

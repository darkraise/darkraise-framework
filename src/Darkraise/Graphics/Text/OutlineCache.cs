using Darkraise.Graphics.Stroking;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Text;

// A font's outlines under a matrix, kept for the next time.
internal sealed class OutlineCache(
    FontInstance font,
    Matrix3x2D matrix,
    double embolden,
    GraphicsLimits limits,
    OutlineStock stock
)
{
    private readonly Dictionary<ushort, GraphicsPath> _paths = [];

    internal GraphicsPath Get(ushort glyphId, CancellationToken cancellationToken)
    {
        if (_paths.TryGetValue(glyphId, out GraphicsPath? kept))
            return kept;

        var sink = new OutlinePathSink();
        font.GetOutline(glyphId, sink, cancellationToken);
        GraphicsPath path = sink.ToPath().Transform(matrix);
        if (embolden > 0 && !path.IsEmpty)
        {
            var pen = new Stroke(embolden) { Join = LineJoin.Miter };
            // The pen's outline is as fine as the glyph seen at 1,024 pixels an em.
            GraphicsPath edge = pen.GetOutline(path, Matrix3x2D.Scale(1024, 1024), limits)
                .Transform(Matrix3x2D.Scale(1.0 / 1024, 1.0 / 1024));
            path = Together(path, edge);
        }

        stock.Take(this, path.Points.Length);
        _paths.Add(glyphId, path);
        return path;
    }

    internal void Clear() => _paths.Clear();

    // The nonzero rule fills what either path does as long as both turn the same way; a union of them costs many times more.
    private static GraphicsPath Together(GraphicsPath glyph, GraphicsPath edge)
    {
        bool isTurned = AreaOf(glyph) * AreaOf(edge) < 0;
        PointD[] points = new PointD[glyph.Points.Length + edge.Points.Length];
        PathVerb[] verbs = new PathVerb[glyph.Verbs.Length + edge.Verbs.Length];
        glyph.Points.CopyTo(points);
        glyph.Verbs.CopyTo(verbs);
        if (isTurned)
            Turn(points.AsSpan(0, glyph.Points.Length), verbs.AsSpan(0, glyph.Verbs.Length));
        edge.Points.CopyTo(points.AsSpan(glyph.Points.Length));
        edge.Verbs.CopyTo(verbs.AsSpan(glyph.Verbs.Length));
        return new GraphicsPath(verbs, points);
    }

    // Each contour from its end to its start.
    private static void Turn(Span<PointD> points, Span<PathVerb> verbs)
    {
        int point = 0;
        for (int start = 0; start < verbs.Length; )
        {
            int end = start + 1;
            int count = 1;
            for (; end < verbs.Length && verbs[end] != PathVerb.Move; end++)
                count += Stroker.PointsOf(verbs[end]);
            points.Slice(point, count).Reverse();
            verbs[(start + 1)..(verbs[end - 1] == PathVerb.Close ? end - 1 : end)].Reverse();
            point += count;
            start = end;
        }
    }

    // Twice the area within the control points, by the way each contour turns.
    private static double AreaOf(GraphicsPath path)
    {
        double area = 0;
        int at = 0;
        PointD first = default;
        PointD last = default;
        foreach (PathVerb verb in path.Verbs)
        {
            if (verb == PathVerb.Move)
            {
                area += Cross(last, first);
                first = last = path.Points[at++];
                continue;
            }
            for (int i = Stroker.PointsOf(verb); i > 0; i--)
            {
                PointD next = path.Points[at++];
                area += Cross(last, next);
                last = next;
            }
        }
        return area + Cross(last, first);
    }

    private static double Cross(PointD one, PointD other) => one.X * other.Y - other.X * one.Y;
}

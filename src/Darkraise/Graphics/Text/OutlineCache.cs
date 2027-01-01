using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Text;

// A font's outlines under a matrix, kept for the next time.
internal sealed class OutlineCache(FontInstance font, Matrix3x2D matrix, double embolden, GraphicsLimits limits)
{
    // What the kept outlines may hold together; past it they are read afresh.
    private const int MaxKeptPoints = 1 << 20;

    private readonly Dictionary<ushort, GraphicsPath> _paths = [];
    private int _keptPoints;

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
            path = path.Combine(edge, PathOperation.Union, limits: limits, cancellationToken: cancellationToken);
        }

        if (_keptPoints + path.Points.Length > MaxKeptPoints)
        {
            _paths.Clear();
            _keptPoints = 0;
        }

        _keptPoints += path.Points.Length;
        _paths.Add(glyphId, path);
        return path;
    }
}

using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Controls.Web;

// The outlines of a run's letters from the start of its baseline, kept to be drawn at any place.
internal sealed class TextOutline : IGlyphOutlineSink
{
    // Each figure's start (one point), its lines (one) and its curves (three), after one another.
    private readonly List<(float X, float Y)> _points = [];
    private readonly List<Segment> _segments = [];

    private enum Segment : byte
    {
        Move,
        Line,
        Curve,
        Close,
    }

    internal long LastUsed { get; set; }

    public void MoveTo(float x, float y) => Add(Segment.Move, (x, y));

    public void LineTo(float x, float y) => Add(Segment.Line, (x, y));

    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        (float fromX, float fromY) = _points.Count > 0 ? _points[^1] : default;
        CubicTo(
            fromX + (controlX - fromX) * 2 / 3,
            fromY + (controlY - fromY) * 2 / 3,
            x + (controlX - x) * 2 / 3,
            y + (controlY - y) * 2 / 3,
            x,
            y
        );
    }

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        Add(Segment.Curve, (control1X, control1Y), (control2X, control2Y), (x, y));

    public void Close() => Add(Segment.Close);

    private void Add(Segment segment, params ReadOnlySpan<(float X, float Y)> points)
    {
        _segments.Add(segment);
        _points.AddRange(points);
    }

    internal void AddTo(IPathBuilder path, float x, float baseline)
    {
        int next = 0;
        (float X, float Y) Next() => (_points[next].X + x, _points[next++].Y + baseline);
        foreach (Segment segment in _segments)
            switch (segment)
            {
                case Segment.Move:
                    (float startX, float startY) = Next();
                    path.MoveTo(startX, startY);
                    break;
                case Segment.Line:
                    (float lineX, float lineY) = Next();
                    path.LineTo(lineX, lineY);
                    break;
                case Segment.Curve:
                    ((float aX, float aY), (float bX, float bY), (float endX, float endY)) = (Next(), Next(), Next());
                    path.BezierTo(aX, aY, bX, bY, endX, endY);
                    break;
                default:
                    path.CloseFigure();
                    break;
            }
    }
}

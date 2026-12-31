using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Subsetting;

// Writes an outline as a simple glyph, its points at whole units.
internal sealed class TrueTypeOutlineWriter : IGlyphOutlineSink
{
    private const int OnCurve = 0x01;
    private const int XShort = 0x02;
    private const int YShort = 0x04;
    private const int Repeat = 0x08;
    private const int XSameOrPositive = 0x10;
    private const int YSameOrPositive = 0x20;

    // Set on the first point, it tells Apple's rasterizer that the contours may overlap, as those of variable fonts do.
    private const int Overlaps = 0x40;

    // What rounding leaves between a middle worked out twice.
    private const float Halfway = 0.01f;

    private readonly List<(int X, int Y, bool IsOnCurve)> _points = [];
    private readonly List<int> _ends = [];
    private readonly List<Point> _contour = [];

    public int PointCount => _points.Count;

    public int ContourCount => _ends.Count;

    public void MoveTo(float x, float y) => Add(x, y, isOnCurve: true);

    public void LineTo(float x, float y) => Add(x, y, isOnCurve: true);

    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        Add(controlX, controlY, isOnCurve: false);
        Add(x, y, isOnCurve: true);
    }

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        throw new NotSupportedException("A TrueType outline has no cubic curves.");

    // The contour goes back to its first point by itself, and a point halfway between two controls is understood. The first
    // one stays, so that the contour starts where it did.
    public void Close()
    {
        if (_contour.Count > 1 && _contour[^1] == _contour[0])
            _contour.RemoveAt(_contour.Count - 1);
        for (int i = 0; i < _contour.Count; i++)
        {
            Point point = _contour[i],
                before = _contour[Math.Max(i - 1, 0)],
                after = _contour[(i + 1) % _contour.Count];
            bool isUnderstood =
                i > 0
                && point.IsOnCurve
                && !before.IsOnCurve
                && !after.IsOnCurve
                && Math.Abs(((before.X + after.X) / 2) - point.X) < Halfway
                && Math.Abs(((before.Y + after.Y) / 2) - point.Y) < Halfway;
            if (!isUnderstood)
                _points.Add((Whole(point.X), Whole(point.Y), point.IsOnCurve));
        }

        _contour.Clear();
        _ends.Add(_points.Count - 1);
    }

    public void Write(SubsetWriter glyph)
    {
        if (_ends.Count == 0)
            return;
        if (_points.Count > ushort.MaxValue || _ends.Count > short.MaxValue)
            throw new ImageLimitExceededException(
                $"The glyph has {_points.Count} points; a TrueType glyph holds {ushort.MaxValue}."
            );
        glyph.WriteUInt16(_ends.Count);
        glyph.WriteUInt16(_points.Min(point => point.X));
        glyph.WriteUInt16(_points.Min(point => point.Y));
        glyph.WriteUInt16(_points.Max(point => point.X));
        glyph.WriteUInt16(_points.Max(point => point.Y));
        foreach (int end in _ends)
            glyph.WriteUInt16(end);
        glyph.WriteUInt16(0);

        var xs = new SubsetWriter();
        var ys = new SubsetWriter();
        int previous = -1,
            run = 0,
            x = 0,
            y = 0;
        foreach ((int nextX, int nextY, bool isOnCurve) in _points)
        {
            int flags =
                (isOnCurve ? OnCurve : 0)
                | (previous < 0 ? Overlaps : 0)
                | Delta(xs, nextX - x, XShort, XSameOrPositive)
                | Delta(ys, nextY - y, YShort, YSameOrPositive);
            (x, y) = (nextX, nextY);
            if (flags == previous && run < byte.MaxValue)
            {
                run++;
                continue;
            }

            WriteFlags(glyph, previous, run);
            (previous, run) = (flags, 0);
        }

        WriteFlags(glyph, previous, run);
        glyph.Write(xs.Written);
        glyph.Write(ys.Written);
    }

    private static void WriteFlags(SubsetWriter glyph, int flags, int run)
    {
        if (flags < 0)
            return;
        glyph.WriteByte(run > 0 ? flags | Repeat : flags);
        if (run > 0)
            glyph.WriteByte(run);
    }

    private static int Delta(SubsetWriter deltas, int delta, int isShort, int isSameOrPositive)
    {
        if (delta == 0)
            return isSameOrPositive;
        if (Math.Abs(delta) <= byte.MaxValue)
        {
            deltas.WriteByte(Math.Abs(delta));
            return isShort | (delta > 0 ? isSameOrPositive : 0);
        }

        // Two points may lie further apart than the number counts; adding it up comes round to the right place.
        deltas.WriteUInt16(delta);
        return 0;
    }

    private void Add(float x, float y, bool isOnCurve) => _contour.Add(new Point(x, y, isOnCurve));

    private static int Whole(float value) =>
        (int)Math.Clamp(MathF.Round(value, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);

    private readonly record struct Point(float X, float Y, bool IsOnCurve);
}

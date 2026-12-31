using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Subsetting;

// Writes an outline as a Type 2 glyph program without hints.
internal sealed class Type2OutlineWriter : IGlyphOutlineSink
{
    private const int LineTo = 5;
    private const int CurveTo = 8;
    private const int EndChar = 14;
    private const int MoveToOperator = 21;
    private const int ShortInteger = 28;
    private const int Fixed = 255;

    // A coordinate is a count of these, so that rounding a step never moves the rest of the outline.
    private const double Steps = 65536;

    private readonly SubsetWriter _target;
    private long _x;
    private long _y;

    public Type2OutlineWriter(SubsetWriter target, float width)
    {
        _target = target;
        Number(Whole(width));
    }

    public void MoveTo(float x, float y)
    {
        Step(x, y);
        _target.WriteByte(MoveToOperator);
    }

    void IGlyphOutlineSink.LineTo(float x, float y)
    {
        Step(x, y);
        _target.WriteByte(LineTo);
    }

    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        double startX = _x / Steps,
            startY = _y / Steps;
        CubicTo(
            (float)(startX + ((controlX - startX) * 2 / 3)),
            (float)(startY + ((controlY - startY) * 2 / 3)),
            (float)(x + ((controlX - x) * 2.0 / 3)),
            (float)(y + ((controlY - y) * 2.0 / 3)),
            x,
            y
        );
    }

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y)
    {
        Step(control1X, control1Y);
        Step(control2X, control2Y);
        Step(x, y);
        _target.WriteByte(CurveTo);
    }

    // A contour goes back to its start by itself.
    public void Close() { }

    public void End() => _target.WriteByte(EndChar);

    private void Step(float x, float y)
    {
        (long nextX, long nextY) = (Whole(x), Whole(y));
        Number(nextX - _x);
        Number(nextY - _y);
        (_x, _y) = (nextX, nextY);
    }

    private static long Whole(float value) => (long)Math.Round(value * Steps);

    private void Number(long value)
    {
        if (value is < int.MinValue or > int.MaxValue)
            throw new ImageLimitExceededException($"The glyph is too large for a CFF font: it steps {value / Steps:F0} units.");
        if (value % (long)Steps != 0)
        {
            _target.WriteByte(Fixed);
            _target.WriteUInt32((uint)(int)value);
            return;
        }

        int whole = (int)(value / (long)Steps);
        switch (whole)
        {
            case >= -107 and <= 107:
                _target.WriteByte(whole + 139);
                break;
            case >= 108 and <= 1131:
                _target.WriteByte(((whole - 108) >> 8) + 247);
                _target.WriteByte(whole - 108);
                break;
            case >= -1131 and <= -108:
                _target.WriteByte(((-whole - 108) >> 8) + 251);
                _target.WriteByte(-whole - 108);
                break;
            default:
                _target.WriteByte(ShortInteger);
                _target.WriteUInt16(whole);
                break;
        }
    }
}

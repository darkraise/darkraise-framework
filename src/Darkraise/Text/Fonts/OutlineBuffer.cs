using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

// Keeps a PostScript outline until its whole program has run, so that a damaged glyph sends nothing.
internal sealed class OutlineBuffer(GlyphWork work, FontMatrix? transform)
{
    private enum Step : byte
    {
        Move,
        Line,
        Cubic,
        Close,
    }

    private Step[] _steps = [];
    private int _stepCount;
    private float[] _values = [];
    private int _valueCount;

    public void MoveTo(double x, double y)
    {
        Add(Step.Move);
        Add(x, y);
    }

    public void LineTo(double x, double y)
    {
        Add(Step.Line);
        Add(x, y);
    }

    public void CubicTo(double control1X, double control1Y, double control2X, double control2Y, double x, double y)
    {
        Add(Step.Cubic);
        Add(control1X, control1Y);
        Add(control2X, control2Y);
        Add(x, y);
    }

    public void Close() => Add(Step.Close);

    public void Send(IGlyphOutlineSink sink)
    {
        ReadOnlySpan<float> next = _values;
        foreach (Step step in _steps.AsSpan(0, _stepCount))
        {
            switch (step)
            {
                case Step.Move:
                    sink.MoveTo(next[0], next[1]);
                    next = next[2..];
                    break;
                case Step.Line:
                    sink.LineTo(next[0], next[1]);
                    next = next[2..];
                    break;
                case Step.Cubic:
                    sink.CubicTo(next[0], next[1], next[2], next[3], next[4], next[5]);
                    next = next[6..];
                    break;
                default:
                    sink.Close();
                    break;
            }
        }
    }

    private void Add(Step step)
    {
        GlyphWork.Reserve(ref _steps, _stepCount, 1);
        _steps[_stepCount++] = step;
    }

    private void Add(double x, double y)
    {
        work.CheckPoints((_valueCount / 2) + 1L);
        if (transform is { } matrix)
        {
            (x, y) = matrix.Apply(x, y);
        }

        GlyphWork.Reserve(ref _values, _valueCount, 2);
        _values[_valueCount++] = Finite(x);
        _values[_valueCount++] = Finite(y);
    }

    private static float Finite(double value) =>
        float.IsFinite((float)value) ? (float)value : throw new MalformedFileException("A point lies too far out.");
}

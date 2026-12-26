using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

internal sealed class TransformedPaint : Paint
{
    private readonly Paint _paint;
    private readonly Matrix3x2D _inverse;
    private readonly bool _paints;

    internal TransformedPaint(Paint paint, in Matrix3x2D matrix)
    {
        _paint = paint;
        _paints = Matrices.TryInvert(matrix, out _inverse);
    }

    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        if (_paints)
            _paint.Fill(Matrices.Then(toPaint, _inverse), x, y, pixels);
        else
            pixels.Clear();
    }
}

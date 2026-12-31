using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

internal sealed class TransformedPaint : Paint
{
    private readonly Matrix3x2D _inverse;
    private readonly bool _paints;

    internal TransformedPaint(Paint paint, in Matrix3x2D matrix)
    {
        (Inner, Matrix) = (paint, matrix);
        _paints = Matrices.TryInvert(matrix, out _inverse);
    }

    internal Paint Inner { get; }

    internal Matrix3x2D Matrix { get; }

    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        if (_paints)
            Inner.Fill(_inverse * toPaint, x, y, pixels);
        else
            pixels.Clear();
    }
}

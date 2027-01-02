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

    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels) =>
        Fill(toPaint, x, y, pixels, CancellationToken.None);

    internal override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels, CancellationToken cancellationToken)
    {
        if (_paints)
            Inner.Fill(_inverse * toPaint, x, y, pixels, cancellationToken);
        else
            pixels.Clear();
    }

    internal override long CountWork(in Matrix3x2D toPaint, RectI area) =>
        _paints ? Inner.CountWork(_inverse * toPaint, area) : 0;
}

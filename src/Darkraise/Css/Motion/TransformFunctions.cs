using Darkraise.Css.Values;

namespace Darkraise.Css.Motion;

/// <summary>What interpolating transform lists needs of their functions: pairs of one kind, and matrices taken apart.</summary>
internal static class TransformFunctions
{
    /// <summary>A 2D matrix in CSS order: <c>matrix(a, b, c, d, e, f)</c>.</summary>
    internal readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        internal static readonly Matrix2D Identity = new(1, 0, 0, 1, 0, 0);

        // This one applied after the other, as the functions of a list are.
        internal Matrix2D Times(Matrix2D o) =>
            new(
                A * o.A + C * o.B,
                B * o.A + D * o.B,
                A * o.C + C * o.D,
                B * o.C + D * o.D,
                A * o.E + C * o.F + E,
                B * o.E + D * o.F + F
            );
    }

    // translateX() is a translate(), scaleY() a scale(), so that they pair with each other.
    internal static CssFunctionValue Primitive(CssFunctionValue function)
    {
        IReadOnlyList<CssValue> a = function.Arguments;
        CssNumeric zero = CssNumeric.Zero;
        CssNumeric one = CssNumeric.Number(1);
        return function.Name switch
        {
            "translate" => new("translate", [a[0], a.Count > 1 ? a[1] : zero]),
            "translatex" => new("translate", [a[0], zero]),
            "translatey" => new("translate", [zero, a[0]]),
            "translate3d" => new("translate", [a[0], a[1]]),
            "translatez" => new("translate", [zero, zero]),
            "scale" => new("scale", [a[0], a.Count > 1 ? a[1] : a[0]]),
            "scalex" => new("scale", [a[0], one]),
            "scaley" => new("scale", [one, a[0]]),
            "scale3d" => new("scale", [a[0], a[1]]),
            "scalez" => new("scale", [one, one]),
            "rotatez" => new("rotate", a),
            "skew" => new("skew", [a[0], a.Count > 1 ? a[1] : new CssNumericLiteral(0, CssUnit.Deg)]),
            _ => function,
        };
    }

    // The function of that kind that does nothing.
    internal static CssFunctionValue Identity(CssFunctionValue primitive) =>
        primitive.Name switch
        {
            "matrix" => Function(Matrix2D.Identity),
            "translate" => new("translate", [CssNumeric.Zero, CssNumeric.Zero]),
            "scale" => new("scale", [CssNumeric.Number(1), CssNumeric.Number(1)]),
            _ => new(primitive.Name, [.. primitive.Arguments.Select(_ => new CssNumericLiteral(0, CssUnit.Deg))]),
        };

    // The functions from that one on as one matrix; null when a percentage makes it depend on the box.
    internal static Matrix2D? Matrix(IReadOnlyList<CssValue> functions, int start, in CssLengthContext lengths)
    {
        Matrix2D matrix = Matrix2D.Identity;
        for (int i = start; i < functions.Count; i++)
        {
            CssFunctionValue function = Primitive((CssFunctionValue)functions[i]);
            var n = new double[6];
            for (int k = 0; k < function.Arguments.Count; k++)
            {
                var argument = (CssNumeric)function.Arguments[k];
                if (argument.HasPercent)
                    return null;
                n[k] = argument.Resolve(lengths, 0);
            }
            matrix = matrix.Times(
                function.Name switch
                {
                    "matrix" => new(n[0], n[1], n[2], n[3], n[4], n[5]),
                    "translate" => new(1, 0, 0, 1, n[0], n[1]),
                    "scale" => new(n[0], 0, 0, n[1], 0, 0),
                    "rotate" => Rotation(n[0]),
                    "skew" => new(1, Tangent(n[1]), Tangent(n[0]), 1, 0, 0),
                    "skewx" => new(1, 0, Tangent(n[0]), 1, 0, 0),
                    _ => new(1, Tangent(n[0]), 0, 1, 0, 0),
                }
            );
        }
        return matrix;
    }

    private static double Tangent(double degrees) => Math.Tan(degrees * Math.PI / 180);

    private static Matrix2D Rotation(double degrees)
    {
        (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(cos, sin, -sin, cos, 0, 0);
    }

    internal static CssFunctionValue Mix(Matrix2D from, Matrix2D to, double progress)
    {
        Parts a = TakeApart(from);
        Parts b = TakeApart(to);
        // Mirrored about one axis on one side and about the other on the other is a half turn.
        if (a.ScaleX < 0 && b.ScaleY < 0 || a.ScaleY < 0 && b.ScaleX < 0)
            a = a with { ScaleX = -a.ScaleX, ScaleY = -a.ScaleY, Angle = a.Angle + (a.Angle < 0 ? 180 : -180) };
        if (Math.Abs(a.Angle - b.Angle) > 180)
            a = a with { Angle = a.Angle + (a.Angle > b.Angle ? -360 : 360) };
        double Between(double x, double y) => x + (y - x) * progress;
        Matrix2D rotation = Rotation(Between(a.Angle, b.Angle));
        var rest = new Matrix2D(
            Between(a.Rest.A, b.Rest.A),
            Between(a.Rest.B, b.Rest.B),
            Between(a.Rest.C, b.Rest.C),
            Between(a.Rest.D, b.Rest.D),
            0,
            0
        );
        var scale = new Matrix2D(Between(a.ScaleX, b.ScaleX), 0, 0, Between(a.ScaleY, b.ScaleY), 0, 0);
        return Function(rotation.Times(rest).Times(scale) with { E = Between(from.E, to.E), F = Between(from.F, to.F) });
    }

    private static CssFunctionValue Function(Matrix2D m) =>
        new("matrix", [.. new[] { m.A, m.B, m.C, m.D, m.E, m.F }.Select(CssNumeric.Number)]);

    private readonly record struct Parts(double ScaleX, double ScaleY, double Angle, Matrix2D Rest);

    // CSS Transforms 1 §12.2, decomposing a 2D matrix: a scale, then what is left of it, then a rotation.
    private static Parts TakeApart(Matrix2D m)
    {
        double scaleX = double.Hypot(m.A, m.B);
        double scaleY = double.Hypot(m.C, m.D);
        if (m.A * m.D - m.B * m.C < 0)
        {
            if (m.A < m.D)
                scaleX = -scaleX;
            else
                scaleY = -scaleY;
        }
        (double ax, double ay) = scaleX != 0 ? (m.A / scaleX, m.B / scaleX) : (m.A, m.B);
        (double bx, double by) = scaleY != 0 ? (m.C / scaleY, m.D / scaleY) : (m.C, m.D);
        double angle = Math.Atan2(ay, ax) * 180 / Math.PI;
        Matrix2D rest = Rotation(-angle).Times(new Matrix2D(ax, ay, bx, by, 0, 0));
        return new Parts(scaleX, scaleY, angle, rest);
    }
}

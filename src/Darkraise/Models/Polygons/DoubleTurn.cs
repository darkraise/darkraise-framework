using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>A turn in double precision, so that a long chain of bones does not drift.</summary>
internal readonly record struct DoubleTurn(double X, double Y, double Z, double W)
{
    /// <summary>What a whole figure with Z up is turned by to stand where Y is up: a quarter back about X.</summary>
    public static readonly DoubleTurn Upright = new(-Math.Sqrt(0.5), 0, 0, Math.Sqrt(0.5));

    /// <summary>A turn about x, y or z, against the clock seen from where the axis points to.</summary>
    public static DoubleTurn About(char axis, double degrees)
    {
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(degrees) / 2);
        return axis switch
        {
            'x' => new(sin, 0, 0, cos),
            'y' => new(0, sin, 0, cos),
            'z' => new(0, 0, sin, cos),
            _ => throw new ArgumentException($"There is no axis '{axis}'; expected is x, y or z."),
        };
    }

    /// <summary>A turn about a direction of length 1, against the clock seen from where it points to.</summary>
    public static DoubleTurn About(Double3 way, double degrees)
    {
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(degrees) / 2);
        return new(way.X * sin, way.Y * sin, way.Z * sin, cos);
    }

    /// <summary>The shortest turn that takes one direction to another, both of length 1.</summary>
    public static DoubleTurn Between(Double3 from, Double3 to)
    {
        double w = 1 + Double3.Dot(from, to);
        Double3 axis = Double3.Cross(from, to);
        if (w < 1e-12)
        {
            // Straight back: every axis across is as short, and one is taken that is surely across.
            axis = Double3.Cross(from, Math.Abs(from.X) < 0.6 ? new Double3(1, 0, 0) : new Double3(0, 1, 0));
            w = 0;
        }

        double length = Math.Sqrt(Double3.Dot(axis, axis) + (w * w));
        return new(axis.X / length, axis.Y / length, axis.Z / length, w / length);
    }

    /// <summary>The turn of length 1, or null when it is none.</summary>
    public static DoubleTurn? Of(Quaternion turn)
    {
        (double x, double y, double z, double w) = (turn.X, turn.Y, turn.Z, turn.W);
        double length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        return length > 0 && double.IsFinite(length) ? new(x / length, y / length, z / length, w / length) : null;
    }

    public DoubleTurn Back => new(-X, -Y, -Z, W);

    /// <summary>How far it turns, in degrees from 0 to 180: the shorter of its two ways.</summary>
    public double Angle => double.RadiansToDegrees(2 * Math.Atan2(new Double3(X, Y, Z).Length(), Math.Abs(W)));

    /// <summary>A share of it about its own axis, by the shorter of its two ways: 0 is none of it, 1 all.</summary>
    public DoubleTurn Part(double share)
    {
        double sine = new Double3(X, Y, Z).Length();
        if (sine < 1e-15)
            return new(0, 0, 0, 1);
        double half = Math.Atan2(sine, Math.Abs(W)) * share;
        double by = Math.Sin(half) / sine * (W < 0 ? -1 : 1);
        return new(X * by, Y * by, Z * by, Math.Cos(half));
    }

    /// <summary>First <paramref name="b"/>, then <paramref name="a"/>.</summary>
    public static DoubleTurn operator *(DoubleTurn a, DoubleTurn b) =>
        new(
            (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
            (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
            (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
            (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z)
        );

    public Double3 Turned(Double3 v)
    {
        var axis = new Double3(X, Y, Z);
        Double3 across = Double3.Cross(axis, v) * 2;
        return v + (across * W) + Double3.Cross(axis, across);
    }

    /// <summary>Sixteen numbers for a turn and the place it leads to, as files have a matrix, a row after the other.</summary>
    public double[] Matrix(Double3 place)
    {
        (Double3 x, Double3 y, Double3 z) = (Turned(new(1, 0, 0)), Turned(new(0, 1, 0)), Turned(new(0, 0, 1)));
        return [x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, place.X, place.Y, place.Z, 1];
    }

    public Quaternion ToSingle() => new((float)X, (float)Y, (float)Z, (float)W);

    /// <summary>
    /// The same angles, chosen so that none jumps against those of the moment before: every turn has two ways to be told, and each
    /// angle any number of whole turns more.
    /// </summary>
    /// <param name="before">The angles of the moment before, or null for the first.</param>
    public double[] Degrees(double[]? before)
    {
        double[] one = Degrees();
        if (before is null)
            return one;
        // Within a thousandth of a millimetre at a metre of the quarter about Y, X and Z are one turn, which is shared out anew: Z stays.
        if (Math.Abs(Math.Abs(one[1]) - 90) < 5e-5)
        {
            double z = before[2];
            double x = one[1] > 0 ? one[0] - one[2] + z : one[0] + one[2] - z;
            one = [x, one[1], z];
        }

        double[] first = Beside(one);
        double[] other = Beside([one[0] + 180, 180 - one[1], one[2] + 180]);
        return Way(first) <= Way(other) ? first : other;

        double[] Beside(double[] angles) =>
            [.. angles.Select((angle, i) => angle - (360 * Math.Round((angle - before[i]) / 360)))];
        double Way(double[] angles) => angles.Select((angle, i) => Math.Abs(angle - before[i])).Max();
    }

    /// <summary>Angles about X, then Y, then Z, in degrees.</summary>
    public double[] Degrees()
    {
        double sine = 2 * ((W * Y) - (X * Z));
        double cosine = Math.Sqrt(Square(1 - (2 * ((Y * Y) + (Z * Z)))) + Square(2 * ((X * Y) + (W * Z))));
        // Turned a quarter about Y the other two are one turn; all of it goes to X.
        (double aboutX, double aboutZ) =
            cosine > 1e-7
                ? (
                    Math.Atan2(2 * ((Y * Z) + (W * X)), 1 - (2 * ((X * X) + (Y * Y)))),
                    Math.Atan2(2 * ((X * Y) + (W * Z)), 1 - (2 * ((Y * Y) + (Z * Z))))
                )
                : (Math.Atan2(-2 * ((Y * Z) - (W * X)), 1 - (2 * ((X * X) + (Z * Z)))), 0);
        return
        [
            double.RadiansToDegrees(aboutX),
            double.RadiansToDegrees(Math.Atan2(sine, cosine)),
            double.RadiansToDegrees(aboutZ),
        ];

        static double Square(double v) => v * v;
    }
}

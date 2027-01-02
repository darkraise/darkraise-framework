namespace Darkraise.Models.Polygons;

/// <summary>A direction or place in double precision, for sums that single precision would blur.</summary>
internal readonly record struct Double3(double X, double Y, double Z)
{
    public Double3(System.Numerics.Vector3 v)
        : this(v.X, v.Y, v.Z) { }

    public static Double3 operator +(Double3 a, Double3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Double3 operator -(Double3 a, Double3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Double3 operator *(Double3 a, double by) => new(a.X * by, a.Y * by, a.Z * by);

    /// <summary>Each number times that of the other.</summary>
    public static Double3 Times(Double3 a, Double3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

    public static double Dot(Double3 a, Double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static Double3 Cross(Double3 a, Double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    public double Length() => Math.Sqrt(Dot(this, this));

    /// <summary>The same direction with length 1; zero stays zero.</summary>
    public Double3 Unit()
    {
        double length = Length();
        return length > 0 ? this * (1 / length) : default;
    }

    public System.Numerics.Vector3 ToSingle() => new((float)X, (float)Y, (float)Z);
}

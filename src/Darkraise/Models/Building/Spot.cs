using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Building;

/// <summary>
/// A point or a direction in the measures of the pictures: <paramref name="X"/> towards the figure's own left,
/// <paramref name="Y"/> towards its back, <paramref name="R"/> the row, downwards, all in dots.
/// </summary>
/// <remarks>These axes are left-handed, so what is wound outwards in the model is wound the other way round here (<see cref="Outward"/>).</remarks>
[Experimental("DRMODEL001")]
internal readonly record struct Spot(double X, double Y, double R)
{
    public double Length => Math.Sqrt(Dot(this, this));

    public static Spot operator +(Spot a, Spot b) => new(a.X + b.X, a.Y + b.Y, a.R + b.R);

    public static Spot operator -(Spot a, Spot b) => new(a.X - b.X, a.Y - b.Y, a.R - b.R);

    public static Spot operator *(Spot a, double by) => new(a.X * by, a.Y * by, a.R * by);

    public static double Dot(Spot a, Spot b) => (a.X * b.X) + (a.Y * b.Y) + (a.R * b.R);

    public static Spot Cross(Spot a, Spot b) =>
        new((a.Y * b.R) - (a.R * b.Y), (a.R * b.X) - (a.X * b.R), (a.X * b.Y) - (a.Y * b.X));

    /// <summary>The direction a triangle faces in the model, as long as twice its area.</summary>
    public static Spot Outward(Spot a, Spot b, Spot c) => Cross(c - a, b - a);

    public static Spot Of(Vector3 place) => new(place.X, place.Y, place.Z);

    /// <summary>The same on the figure's other side.</summary>
    public Spot Turned() => this with { X = -X };

    public Vector3 ToVector() => new((float)X, (float)Y, (float)R);

    /// <summary>The direction alone; none when the length is 0.</summary>
    public Spot Unit()
    {
        double length = Length;
        return length > 1e-12 ? this * (1 / length) : default;
    }
}

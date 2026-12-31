using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>Ways that lead off a skin, spread evenly and as light falls: more of them straight off it than along it.</summary>
internal static class EvenRays
{
    /// <summary>The turn from one ray to the next round the normal that spreads them evenly.</summary>
    private const double GoldenAngle = 2.399963229728653;

    /// <summary>Unit vectors on the side of +Z, which stands for the skin's normal.</summary>
    /// <param name="count">How many.</param>
    public static Vector3[] Of(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(ray =>
                {
                    double share = (ray + 0.5) / count;
                    (double sin, double cos) = Math.SinCos(ray * GoldenAngle);
                    double off = Math.Sqrt(share);
                    return new Vector3((float)(off * cos), (float)(off * sin), (float)Math.Sqrt(1 - share));
                }),
        ];

    /// <summary>Two unit vectors across a normal and each other: what a ray's X and Y stand for.</summary>
    /// <param name="normal">A unit vector.</param>
    public static (Vector3 Side, Vector3 Other) Across(Vector3 normal)
    {
        Vector3 side = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.X) > 0.5f ? Vector3.UnitY : Vector3.UnitX));
        return (side, Vector3.Cross(normal, side));
    }
}

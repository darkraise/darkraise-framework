using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Normals reckoned in single precision, every sum and product rounded in the order in which modelling programs do it. A
/// normal that points straight up but for its last digit still turns a pattern of rays by the sign of that digit, so shade
/// comes out the same only when the digits do.
/// </summary>
internal static class SingleNormals
{
    /// <summary>
    /// Normals that cancel out leave no more than this share of their weights: points in single precision bend a small card
    /// that lies far out, and its sides are bent otherwise when they are cut otherwise. A real fold leaves as little only
    /// when it is open by less than 0.04 degrees.
    /// </summary>
    public const float Rest = 3e-4f;

    /// <summary>The direction each face looks, whether it is flat or not; zero without an area.</summary>
    public static Vector3[] OfFaces(
        ReadOnlySpan<Vector3> points,
        ReadOnlySpan<int> corners,
        ReadOnlySpan<int> sizes,
        CancellationToken cancellationToken
    )
    {
        var normals = new Vector3[sizes.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            Pause(face, cancellationToken);
            ReadOnlySpan<int> own = corners.Slice(first, sizes[face]);
            Vector3 sum = default;
            Vector3 from = points[own[^1]];
            foreach (int corner in own)
            {
                Vector3 to = points[corner];
                sum.X += (from.Y - to.Y) * (from.Z + to.Z);
                sum.Y += (from.Z - to.Z) * (from.X + to.X);
                sum.Z += (from.X - to.X) * (from.Y + to.Y);
                from = to;
            }

            float length = MathF.Sqrt(Dot(sum, sum));
            float share = length > 0 ? 1 / length : 0;
            normals[face] = new Vector3(sum.X * share, sum.Y * share, sum.Z * share);
        }

        return normals;
    }

    /// <summary>
    /// For each point the mean of its corners' normals, each weighted by its face's angle there. A corner has the normal
    /// given for it or, without any, its face's. Where they cancel out, what rounding leaves of them points anywhere;
    /// it becomes zero when <paramref name="dropRest"/> says so, where modelling programs keep it.
    /// </summary>
    public static Vector3[] OfPoints(
        ReadOnlySpan<Vector3> points,
        ReadOnlySpan<int> corners,
        ReadOnlySpan<int> sizes,
        ReadOnlySpan<Vector3> given,
        bool dropRest,
        CancellationToken cancellationToken
    )
    {
        Vector3[] faces = given.IsEmpty ? OfFaces(points, corners, sizes, cancellationToken) : [];
        var normals = new Vector3[points.Length];
        float[] weights = new float[points.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            Pause(face, cancellationToken);
            ReadOnlySpan<int> own = corners.Slice(first, sizes[face]);
            for (int i = 0; i < own.Length; i++)
            {
                Vector3 at = points[own[i]];
                Vector3 back = Unit(points[own[(i + own.Length - 1) % own.Length]] - at);
                Vector3 on = Unit(points[own[(i + 1) % own.Length]] - at);
                float angle = Angle(Dot(back, on));
                normals[own[i]] += (given.IsEmpty ? faces[face] : given[first + i]) * angle;
                weights[own[i]] += angle;
            }
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] = dropRest && CancelsOut(normals[i], weights[i]) ? default : Unit(normals[i]);
        return normals;
    }

    /// <summary>Whether a sum of normals is no more than what rounding leaves of normals that cancel out.</summary>
    public static bool CancelsOut(Vector3 sum, float weight) => sum.Length() <= weight * Rest;

    // Summed from X to Z and nothing else: another order gives another last digit.
    public static float Dot(Vector3 a, Vector3 b)
    {
        float sum = a.X * b.X;
        sum += a.Y * b.Y;
        return sum + (a.Z * b.Z);
    }

    public static Vector3 Cross(Vector3 a, Vector3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    /// <summary>The same direction with length 1; zero stays zero.</summary>
    public static Vector3 Unit(Vector3 way)
    {
        float length = MathF.Sqrt(Dot(way, way));
        return length > 0 ? new Vector3(way.X / length, way.Y / length, way.Z / length) : default;
    }

    /// <summary>The angle of a cosine by a cubic: <c>fast_acos</c> of OpenImageIO, good to 0.00005 radians.</summary>
    public static float Angle(float cosine)
    {
        float x = MathF.Abs(cosine);
        // Not the same as x: what is lost below 1 stays lost.
        x = x < 1 ? 1 - (1 - x) : 1;
        float cubic = (((((-0.02164095f * x) + 0.077980478f) * x) - 0.213300989f) * x) + 1.5707963267f;
        float angle = MathF.Sqrt(1 - x) * cubic;
        return cosine < 0 ? MathF.PI - angle : angle;
    }

    private static void Pause(int face, CancellationToken cancellationToken)
    {
        if ((face & 0xFFF) == 0)
            cancellationToken.ThrowIfCancellationRequested();
    }
}

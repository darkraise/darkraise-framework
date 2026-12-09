using System.Numerics;

namespace Darkraise.Models.Wavefront;

/// <summary>
/// Splits one polygon into triangles that keep its winding: a fan when it is convex, ear clipping on the plane of its
/// Newell normal when it is concave.
/// </summary>
internal static class ObjTriangulator
{
    // Ear clipping costs the square of the corner count; a larger concave polygon is fanned, which bounds the work a
    // hostile file can ask for per corner.
    public const int MaxClippedCorners = 256;

    /// <summary>Appends the triangles of <paramref name="corners"/> to <paramref name="triangles"/> as corner positions.</summary>
    public static void Triangulate(ReadOnlySpan<Vector3> corners, List<int> triangles)
    {
        int count = corners.Length;
        if (count == 3 || count > MaxClippedCorners)
        {
            Fan(count, triangles);
            return;
        }

        Vector2[] flat = Project(corners);
        if (IsConvex(flat))
        {
            Fan(count, triangles);
            return;
        }

        Clip(flat, triangles);
    }

    private static void Fan(int count, List<int> triangles)
    {
        for (int i = 1; i < count - 1; i++)
            triangles.AddRange([0, i, i + 1]);
    }

    // The polygon on the plane its normal is most aligned with, mirrored so that it winds counter-clockwise.
    private static Vector2[] Project(ReadOnlySpan<Vector3> corners)
    {
        Vector3 normal = Vector3.Zero;
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 a = corners[i];
            Vector3 b = corners[(i + 1) % corners.Length];
            normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }

        Vector3 size = Vector3.Abs(normal);
        var flat = new Vector2[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 c = corners[i];
            flat[i] =
                size.Z >= size.X && size.Z >= size.Y ? new Vector2(c.X, normal.Z >= 0 ? c.Y : -c.Y)
                : size.X >= size.Y ? new Vector2(c.Y, normal.X >= 0 ? c.Z : -c.Z)
                : new Vector2(c.Z, normal.Y >= 0 ? c.X : -c.X);
        }

        return flat;
    }

    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static bool IsConvex(Vector2[] flat)
    {
        for (int i = 0; i < flat.Length; i++)
        {
            if (Cross(flat[i], flat[(i + 1) % flat.Length], flat[(i + 2) % flat.Length]) < 0)
                return false;
        }

        return true;
    }

    private static void Clip(Vector2[] flat, List<int> triangles)
    {
        int count = flat.Length;
        var previous = new int[count];
        var next = new int[count];
        var ear = new bool[count];
        for (int i = 0; i < count; i++)
        {
            previous[i] = (i + count - 1) % count;
            next[i] = (i + 1) % count;
        }

        for (int i = 0; i < count; i++)
            ear[i] = IsEar(i);

        int left = count;
        int at = 0;
        int sinceClip = 0;
        while (left > 3)
        {
            if (sinceClip > left)
                break;
            if (!ear[at])
            {
                at = next[at];
                sinceClip++;
                continue;
            }

            int before = previous[at];
            int after = next[at];
            triangles.AddRange([before, at, after]);
            next[before] = after;
            previous[after] = before;
            left--;
            ear[before] = IsEar(before);
            ear[after] = IsEar(after);
            at = after;
            sinceClip = 0;
        }

        // What is left is a triangle, or a degenerate or self-crossing rest that no ear can clip: fan it.
        int first = at;
        for (int b = next[first]; next[b] != first; b = next[b])
            triangles.AddRange([first, b, next[b]]);

        bool IsEar(int corner)
        {
            Vector2 a = flat[previous[corner]];
            Vector2 b = flat[corner];
            Vector2 c = flat[next[corner]];
            if (Cross(a, b, c) <= 0)
                return false;
            for (int p = next[next[corner]]; p != previous[corner]; p = next[p])
            {
                Vector2 point = flat[p];
                if (Cross(a, b, point) >= 0 && Cross(b, c, point) >= 0 && Cross(c, a, point) >= 0)
                    return false;
            }

            return true;
        }
    }
}

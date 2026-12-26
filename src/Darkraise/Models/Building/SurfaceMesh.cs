using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Building;

/// <summary>
/// Turns a <see cref="Surface"/> into triangles of the model: metres, normals that are smooth but where two faces meet at
/// more than <see cref="SharpDegrees"/>, and each point's place in its shape as the first texture coordinate set.
/// </summary>
[Experimental("DRMODEL001")]
internal static class SurfaceMesh
{
    public const double SharpDegrees = 55;

    public static MeshPrimitive Of(
        Surface surface,
        double metresPerDot,
        double groundRow,
        int material,
        CancellationToken cancellationToken
    )
    {
        var positions = new Vector3[surface.Places.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            Spot place = surface.Places[i];
            positions[i] = new Vector3(
                (float)(place.X * metresPerDot),
                (float)((groundRow - place.R) * metresPerDot),
                (float)(-place.Y * metresPerDot)
            );
        }

        // Where a shape runs out in a point, faces shrink to lines: they close nothing and are left out.
        var corners = new List<int>();
        foreach ((int a, int b, int c) in surface.Triangles())
            if (positions[a] != positions[b] && positions[b] != positions[c] && positions[c] != positions[a])
                corners.AddRange([a, b, c]);
        cancellationToken.ThrowIfCancellationRequested();

        var facing = new Spot[corners.Count / 3];
        for (int t = 0; t < facing.Length; t++)
            facing[t] = Spot.Outward(Corner(3 * t), Corner((3 * t) + 1), Corner((3 * t) + 2)).Unit();
        int[] groups = SmoothGroups(corners, facing, cancellationToken);
        var normals = new Spot[corners.Count];
        for (int i = 0; i < corners.Count; i++)
        {
            int first = i - (i % 3);
            double angle = Surface.AngleAt(Corner(i), Corner(first + ((i + 1) % 3)), Corner(first + ((i + 2) % 3)));
            normals[Root(groups, i)] += facing[i / 3] * angle;
        }

        var numbers = new Dictionary<(int Group, bool Behind), uint>();
        var points = new List<Vector3>();
        var directions = new List<Vector3>();
        var places = new List<Vector2>();
        var indices = new uint[corners.Count];
        for (int i = 0; i < indices.Length; i++)
        {
            int point = corners[i];
            double across = surface.Across[point];
            // The face that closes a ring reaches from its last point to 1, not back to 0.
            bool behind = surface.IsRing && across < 0.5 && ClosesTheRing(i - (i % 3));
            int group = Root(groups, i);
            if (!numbers.TryGetValue((group, behind), out uint number))
            {
                number = (uint)points.Count;
                numbers.Add((group, behind), number);
                points.Add(positions[point]);
                Spot normal = normals[group].Unit();
                directions.Add(
                    normal == default ? Vector3.UnitY : new Vector3((float)normal.X, (float)-normal.R, (float)-normal.Y)
                );
                places.Add(new Vector2((float)Math.Min(1, across + (behind ? 1 : 0)), (float)surface.Along[point]));
            }

            indices[i] = number;
        }

        return new MeshPrimitive
        {
            Positions = points.ToArray(),
            Normals = directions.ToArray(),
            TexCoords = [places.ToArray()],
            Indices = indices,
            Material = material,
        };

        Spot Corner(int i) => surface.Places[corners[i]];

        bool ClosesTheRing(int first)
        {
            (double a, double b, double c) = (
                surface.Across[corners[first]],
                surface.Across[corners[first + 1]],
                surface.Across[corners[first + 2]]
            );
            return Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c)) > 0.5;
        }
    }

    /// <summary>For every corner of every triangle, the corner whose normal it shares, found with <see cref="Root"/>.</summary>
    private static int[] SmoothGroups(List<int> corners, Spot[] facing, CancellationToken cancellationToken)
    {
        double smooth = Math.Cos(SharpDegrees * Math.PI / 180);
        int[] groups = [.. Enumerable.Range(0, corners.Count)];
        var edges = new Dictionary<(int Low, int High), (int AtLow, int AtHigh)>();
        for (int i = 0; i < corners.Count; i++)
        {
            if (i % 3072 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int next = i - (i % 3) + ((i + 1) % 3);
            (int low, int high) = corners[i] < corners[next] ? (i, next) : (next, i);
            (int, int) key = (corners[low], corners[high]);
            if (!edges.TryGetValue(key, out (int AtLow, int AtHigh) other))
            {
                edges.Add(key, (low, high));
                continue;
            }

            Spot a = facing[low / 3];
            Spot b = facing[other.AtLow / 3];
            if (a != default && b != default && Spot.Dot(a, b) < smooth)
                continue;
            Join(groups, low, other.AtLow);
            Join(groups, high, other.AtHigh);
        }

        return groups;
    }

    private static int Root(int[] groups, int i)
    {
        while (groups[i] != i)
            i = groups[i] = groups[groups[i]];
        return i;
    }

    private static void Join(int[] groups, int a, int b)
    {
        (a, b) = (Root(groups, a), Root(groups, b));
        groups[Math.Max(a, b)] = Math.Min(a, b);
    }
}

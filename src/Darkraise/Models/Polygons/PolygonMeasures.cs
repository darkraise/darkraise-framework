using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>What tells whether a <see cref="PolygonMesh"/> is closed and looks outwards.</summary>
/// <param name="Edges">How many edges it has.</param>
/// <param name="OpenEdges">How many of them have not exactly two faces.</param>
/// <param name="Inward">
/// The share of its area, 0 to 1, that looks inwards: from the middle of such a triangle a ray along its normal meets an
/// odd number of faces; one that meets more than 64 says nothing, and its triangle does not count as inward. The meshes of
/// an opened file are measured each by itself.
/// </param>
[Experimental("DRMODEL001")]
public sealed record PolygonMeasures(int Edges, int OpenEdges, double Inward)
{
    // Past so many hits a ray runs along a face, and its count says nothing.
    internal const int MostHits = 64;

    // How far a ray starts off its face, and goes on behind a face it has met, as a share of the mesh's size.
    private const float Off = 1e-5f;

    // The same as a share of how far out the mesh lies: single precision swallows a smaller step there.
    private const float OffFarOut = 1e-6f;

    /// <summary>Measures a mesh.</summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Its measures.</returns>
    public static PolygonMeasures Of(PolygonMesh mesh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        cancellationToken.ThrowIfCancellationRequested();
        (int edges, int open) = CountEdges(mesh, cancellationToken);
        return new PolygonMeasures(edges, open, InwardShare(mesh, cancellationToken));
    }

    /// <summary>How far off a face a ray has to start so that it does not meet that face again.</summary>
    internal static float OffFace(Vector3 low, Vector3 high)
    {
        Vector3 size = high - low;
        Vector3 far = Vector3.Max(Vector3.Abs(low), Vector3.Abs(high));
        return MathF.Max(
            Off * MathF.Max(size.X, MathF.Max(size.Y, size.Z)),
            OffFarOut * MathF.Max(far.X, MathF.Max(far.Y, far.Z))
        );
    }

    private static (int Edges, int Open) CountEdges(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        var faces = new Dictionary<(int, int), int>(corners.Length);
        int first = 0;
        foreach (int size in mesh.Sizes.Span)
        {
            if ((first & 0xFFF) < size)
                cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < size; i++)
            {
                (int a, int b) = (corners[first + i], corners[first + ((i + 1) % size)]);
                CollectionsMarshal.GetValueRefOrAddDefault(faces, (Math.Min(a, b), Math.Max(a, b)), out _)++;
            }

            first += size;
        }

        return (faces.Count, faces.Values.Count(count => count != 2));
    }

    private static double InwardShare(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        (List<int> cut, List<int> faceOf) = PolygonMesh.Triangles(mesh, cancellationToken);
        double all = 0;
        double inward = 0;
        foreach (
            IGrouping<int, int> one in Enumerable
                .Range(0, faceOf.Count)
                .GroupBy(t => mesh.FaceMeshes.Length == 0 ? 0 : mesh.FaceMeshes.Span[faceOf[t]])
        )
        {
            uint[] indices = [.. one.SelectMany(t => new[] { Point(t, 0), Point(t, 1), Point(t, 2) })];
            (double area, double bad) = Inwards(mesh.Points, indices, cancellationToken);
            all += area;
            inward += bad;
        }

        return all > 0 ? inward / all : 0;

        uint Point(int triangle, int corner) => (uint)mesh.Corners.Span[cut[(triangle * 3) + corner]];
    }

    /// <summary>The area of some triangles, and of those that look inwards among them, or in <paramref name="whole"/>.</summary>
    internal static (double All, double Inward) Inwards(
        ReadOnlyMemory<Vector3> points,
        uint[] indices,
        CancellationToken cancellationToken,
        MeshSurfaceIndex? whole = null
    )
    {
        MeshSurfaceIndex index = whole ?? MeshSurfaceIndex.Build(points, indices);
        float off = OffFace(index.Bounds.Min, index.Bounds.Max);
        double[] areas = new double[indices.Length / 3];
        bool[] inwards = new bool[areas.Length];
        Parallel.For(
            0,
            areas.Length,
            new ParallelOptions { CancellationToken = cancellationToken },
            t =>
            {
                (Vector3 a, Vector3 b, Vector3 c) = (At((t * 3) + 0), At((t * 3) + 1), At((t * 3) + 2));
                Vector3 normal = Vector3.Cross(b - a, c - a);
                float length = normal.Length();
                if (!(length > 0))
                    return;
                normal /= length;
                areas[t] = length / 2;
                Vector3 from = ((a + b + c) / 3) + (normal * off);
                int hits = 0;
                while (hits <= MostHits && index.Raycast(from, normal) is SurfaceHit hit)
                {
                    hits++;
                    from = hit.Position + (normal * off);
                }

                inwards[t] = hits <= MostHits && hits % 2 == 1;
            }
        );
        double inward = 0;
        for (int t = 0; t < areas.Length; t++)
            inward += inwards[t] ? areas[t] : 0;
        return (areas.Sum(), inward);

        Vector3 At(int corner) => points.Span[(int)indices[corner]];
    }
}

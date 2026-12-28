using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>Does <see cref="BacksStep"/>.</summary>
[Experimental("DRMODEL001")]
internal static class BackFaces
{
    // A ray leaves the back of a face this far behind it, in metres, or it would meet the face itself.
    private const double OffTheFace = 1e-4;

    // A point whose faces stand at an angle goes farther than the offset, but no more than by this.
    private const double LeastLean = 0.5;

    public static PolygonMesh Give(PolygonMesh mesh, BacksStep step, PolygonLimits limits, ParallelOptions parallel)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Rays, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Rays, limits.MaxRays, nameof(step));
        mesh.Check();
        int[] seen = Seen(mesh, step, parallel);
        if (seen.Length == 0)
            return mesh;
        limits.CheckPoints(mesh.Points.Length + (long)mesh.Corners.Length, "points with the backs");
        return Twins(mesh, seen, step.Offset, limits);
    }

    /// <summary>The faces whose back can be seen, in their order.</summary>
    private static int[] Seen(PolygonMesh mesh, BacksStep step, ParallelOptions parallel)
    {
        const int Chunk = 64;
        int[] open = Open(mesh, parallel.CancellationToken);
        if (open.Length == 0)
            return [];
        int[] first = new int[mesh.Sizes.Length];
        for (int face = 1; face < first.Length; face++)
            first[face] = first[face - 1] + mesh.Sizes.Span[face - 1];
        uint[] triangles = RayShade.Triangles(mesh, parallel.CancellationToken);
        // From the rim to the middle and mirrored: in a narrow fold it hangs on the very rays whether one gets away, and these
        // are the ones that modelling scripts turn by a face's normal, not by its back.
        Double3[] rays = [.. RayShade.Spread(step.Rays, true).Select(ray => new Double3(-ray.X, ray.Y, ray.Z))];
        bool[] seen = new bool[open.Length];
        foreach (IReadOnlyList<PolygonTurn> pose in step.Poses)
        {
            ReadOnlyMemory<Vector3> points =
                pose.Count == 0 ? mesh.Points : new PoseStep([], pose).Run(mesh, null, parallel.CancellationToken).Points;
            var surface = MeshSurfaceIndex.Build(points, triangles);
            Parallel.For(
                0,
                (open.Length + Chunk - 1) / Chunk,
                parallel,
                chunk =>
                {
                    int end = Math.Min(open.Length, (chunk + 1) * Chunk);
                    for (int i = chunk * Chunk; i < end; i++)
                    {
                        int face = open[i];
                        ReadOnlySpan<int> own = mesh.Corners.Span.Slice(first[face], mesh.Sizes.Span[face]);
                        seen[i] |= IsSeen(surface, own, points.Span, rays, step.Reach);
                    }
                }
            );
        }

        return [.. open.Where((_, i) => seen[i])];
    }

    /// <summary>Whether a ray from the middle of a face's back gets away.</summary>
    private static bool IsSeen(
        MeshSurfaceIndex surface,
        ReadOnlySpan<int> face,
        ReadOnlySpan<Vector3> points,
        Double3[] rays,
        float reach
    )
    {
        Double3 back = NormalSmoothing.FaceNormal(face, points) * -1;
        if (back == default)
            return false;
        Double3 middle = default;
        foreach (int point in face)
            middle += new Double3(points[point]) * (1.0 / face.Length);
        Vector3 from = (middle + (back * OffTheFace)).ToSingle();
        (Double3 side, Double3 up) = RayShade.Across(back);
        foreach (Double3 ray in rays)
        {
            if (surface.Meets(from, ((side * ray.X) + (up * ray.Y) + (back * ray.Z)).ToSingle(), reach, reach) == 0)
                return true;
        }

        return false;
    }

    /// <summary>The faces of every piece with an edge that has one face alone.</summary>
    private static int[] Open(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        int[] corners = mesh.Corners.ToArray();
        FaceGraph graph = FaceGraph.Of(corners, mesh.Sizes.ToArray(), mesh.Points.Length, cancellationToken);
        int[] piece = mesh.PieceOfPoints(out int pieces);
        bool[] open = new bool[pieces];
        for (int edge = 0; edge < graph.EdgeEnds.Count; edge++)
            open[piece[graph.EdgeEnds[edge].A]] |= graph.IsBorder(edge) && !graph.IsTorn(edge);
        var faces = new List<int>();
        int first = 0;
        for (int face = 0; face < graph.Sizes.Length; first += graph.Sizes[face++])
        {
            if (open[piece[corners[first]]])
                faces.Add(face);
        }

        return [.. faces];
    }

    /// <summary>The mesh, and after its own faces a turned one behind each of those that are asked for.</summary>
    private static PolygonMesh Twins(PolygonMesh mesh, int[] faces, double offset, PolygonLimits limits)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        int[] first = new int[mesh.Sizes.Length + 1];
        for (int face = 0; face < mesh.Sizes.Length; face++)
            first[face + 1] = first[face] + mesh.Sizes.Span[face];

        // Where a point goes: along the mean of its turned faces' normals, by the angle each has there.
        var ways = new Dictionary<int, (Double3 Way, Double3 Normals, int Faces)>();
        foreach (int face in faces)
        {
            ReadOnlySpan<int> own = corners[first[face]..first[face + 1]];
            Double3 back = NormalSmoothing.FaceNormal(own, points) * -1;
            for (int i = 0; i < own.Length; i++)
            {
                (Double3 way, Double3 normals, int count) = ways.GetValueOrDefault(own[i]);
                double angle = NormalSmoothing.AngleAt(own, i, points);
                ways[own[i]] = (way + (back * angle), normals + back, count + 1);
            }
        }

        var places = new List<Vector3>(points.Length + ways.Count);
        places.AddRange(points);
        List<int> origins = [.. Enumerable.Range(0, points.Length)];
        var twinOf = new Dictionary<int, int>(ways.Count);
        foreach ((int point, (Double3 sum, Double3 normals, int count)) in ways)
        {
            Double3 way = sum.Unit();
            double lean = Double3.Dot(way, normals) / count;
            twinOf[point] = places.Count;
            places.Add((new Double3(points[point]) + (way * (offset / Math.Max(lean, LeastLean)))).ToSingle());
            origins.Add(point);
        }

        limits.CheckPoints(places.Count, "points with the backs");
        List<int> from = [.. Enumerable.Range(0, corners.Length)];
        List<int> on = [.. corners];
        List<int> sizes = [.. mesh.Sizes.Span];
        List<int> of = [.. Enumerable.Range(0, mesh.Sizes.Length)];
        foreach (int face in faces)
        {
            for (int corner = first[face + 1] - 1; corner >= first[face]; corner--)
            {
                from.Add(corner);
                on.Add(twinOf[corners[corner]]);
            }

            sizes.Add(first[face + 1] - first[face]);
            of.Add(face);
        }

        limits.CheckPoints(from.Count, "corners with the backs");
        PolygonMesh made = mesh.Take([.. from], [.. sizes], [.. of], [.. on], places, origins);
        if (made.Normals.Length == 0)
            return made;
        Vector3[] turned = made.Normals.ToArray();
        for (int corner = corners.Length; corner < turned.Length; corner++)
            turned[corner] = -turned[corner];
        return made.With(normals: turned);
    }
}

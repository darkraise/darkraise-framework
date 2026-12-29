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

    // And one that looks on through the face begins so far before it.
    private const double PastTheFace = 1e-6;

    // A point whose faces stand at an angle goes farther than the offset, but no more than so many times as far.
    private const double Farthest = 2;

    // Holds a point back where its faces say nothing, along a flat sheet or a ridge. No place shifts by more than about
    // a ten thousandth of the offset by it.
    private const double Hold = 1e-5;

    public static PolygonMesh Give(PolygonMesh mesh, BacksStep step, PolygonLimits limits, ParallelOptions parallel)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Rays, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Rays, limits.MaxRays, nameof(step));
        mesh.Check();
        int[] seen = Seen(mesh, step, parallel);
        if (seen.Length == 0)
            return mesh;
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
                        seen[i] |= IsSeen(surface, own, points.Span, rays, step.Reach, step.Offset, parallel.CancellationToken);
                    }
                }
            );
        }

        return [.. open.Where((_, i) => seen[i])];
    }

    /// <summary>
    /// Whether a ray gets away from a face's back: from its middle or, because a large face may be hidden there alone, from
    /// halfway to one of its corners.
    /// </summary>
    private static bool IsSeen(
        MeshSurfaceIndex surface,
        ReadOnlySpan<int> face,
        ReadOnlySpan<Vector3> points,
        Double3[] rays,
        float reach,
        float offset,
        CancellationToken cancellationToken
    )
    {
        Double3 back = NormalSmoothing.FaceNormal(face, points) * -1;
        if (back == default)
            return false;
        Double3 middle = default;
        foreach (int point in face)
            middle += new Double3(points[point]) * (1.0 / face.Length);
        (Double3 side, Double3 up) = RayShade.Across(back);
        // The middle of a face often lies on the line between two triangles of its lining, where a ray may miss both.
        Double3 aside =
            ((new Double3(points[face[1]]) - new Double3(points[face[0]])) * 0.0011)
            + ((new Double3(points[face[2]]) - new Double3(points[face[1]])) * 0.0007);
        for (int place = -1; place < face.Length; place++)
        {
            // A face may have very many corners.
            cancellationToken.ThrowIfCancellationRequested();
            Double3 on = place < 0 ? middle : (middle + new Double3(points[face[place]])) * 0.5;
            if (IsLined(surface, on, back, offset) || IsLined(surface, on + aside, back, offset))
            {
                // A twin covers the lining all over, not at its corners alone.
                if (place < 0)
                    return false;
                continue;
            }

            Vector3 from = (on + (back * OffTheFace)).ToSingle();
            foreach (Double3 ray in rays)
            {
                if (surface.Meets(from, ((side * ray.X) + (up * ray.Y) + (back * ray.Z)).ToSingle(), reach, reach) == 0)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether something that looks the way a face's twin would lies nearer behind the face than the twin, on the very place of the
    /// face, or a hair before it, where two layers cross: it is what is seen there already, and the twin would cover it.
    /// </summary>
    private static bool IsLined(MeshSurfaceIndex surface, Double3 on, Double3 back, double offset)
    {
        Vector3 way = (back * -1).ToSingle();
        // Single precision tells places apart by less, the farther out they lie.
        double hair = PastTheFace * Math.Max(1, Math.Max(Math.Abs(on.X), Math.Max(Math.Abs(on.Y), Math.Abs(on.Z))));
        return Meets(on + (back * offset), offset)
            || Meets(on - (back * PastTheFace), OffTheFace)
            // Of two faces on one place a ray meets either first, so here only those that look back are asked for.
            || surface.MeetsFacing((on + (back * hair)).ToSingle(), way, (float)(2 * hair));

        bool Meets(Double3 from, double reach) =>
            surface.Raycast(from.ToSingle(), way, (float)reach) is SurfaceHit hit
            && Double3.Dot(new Double3(hit.Normal), back) > 0;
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

        // Before the memory is taken.
        limits.CheckPoints(corners.Length + faces.Sum(face => (long)mesh.Sizes.Span[face]), "corners with the backs");
        var planes = new Dictionary<int, FacePlanes>();
        foreach (int face in faces)
        {
            ReadOnlySpan<int> own = corners[first[face]..first[face + 1]];
            Double3 back = NormalSmoothing.FaceNormal(own, points) * -1;
            for (int i = 0; i < own.Length; i++)
                planes[own[i]] = planes.GetValueOrDefault(own[i]).With(back, NormalSmoothing.AngleAt(own, i, points));
        }

        limits.CheckPoints(points.Length + (long)planes.Count, "points with the backs");
        var places = new List<Vector3>(points.Length + planes.Count);
        places.AddRange(points);
        List<int> origins = [.. Enumerable.Range(0, points.Length)];
        var twinOf = new Dictionary<int, int>(planes.Count);
        foreach ((int point, FacePlanes round) in planes)
        {
            twinOf[point] = places.Count;
            places.Add((new Double3(points[point]) + (round.Way() * offset)).ToSingle());
            origins.Add(point);
        }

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

        PolygonMesh made = mesh.Take([.. from], [.. sizes], [.. of], [.. on], places, origins);
        if (made.Normals.Length == 0)
            return made;
        Vector3[] turned = made.Normals.ToArray();
        for (int corner = corners.Length; corner < turned.Length; corner++)
            turned[corner] = -turned[corner];
        return made.With(normals: turned);
    }

    /// <summary>The turned faces round a point, each counting by its angle there.</summary>
    /// <param name="X">With <paramref name="Y"/> and <paramref name="Z"/> the rows of the sum of each normal times itself.</param>
    /// <param name="Y">The second row.</param>
    /// <param name="Z">The third row.</param>
    /// <param name="Normals">The sum of the normals.</param>
    /// <param name="Weight">The sum of the angles.</param>
    private readonly record struct FacePlanes(Double3 X, Double3 Y, Double3 Z, Double3 Normals, double Weight)
    {
        public FacePlanes With(Double3 normal, double angle)
        {
            Double3 by = normal * angle;
            return new FacePlanes(X + (by * normal.X), Y + (by * normal.Y), Z + (by * normal.Z), Normals + by, Weight + angle);
        }

        /// <summary>Where the point goes so that each of its faces ends 1 behind where it was: exactly, when they lie in
        /// up to three planes, else as nearly as the least squares have it.</summary>
        public Double3 Way()
        {
            double hold = Weight * Hold;
            var (x, y, z) = (X + new Double3(hold, 0, 0), Y + new Double3(0, hold, 0), Z + new Double3(0, 0, hold));
            Double3 yz = Double3.Cross(y, z);
            double whole = Double3.Dot(x, yz);
            if (!(whole > 0))
                return default;
            Double3 way =
                ((yz * Normals.X) + (Double3.Cross(z, x) * Normals.Y) + (Double3.Cross(x, y) * Normals.Z)) * (1 / whole);
            double length = Math.Sqrt(Double3.Dot(way, way));
            return length > Farthest ? way * (Farthest / length) : way;
        }
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>The normals of a <see cref="PolygonMesh"/>.</summary>
[Experimental("DRMODEL001")]
public static class NormalSmoothing
{
    // Points this near each other are one place where a mesh was split, for a seam or a second sheet; metres.
    private const double SamePlace = 1e-5;

    /// <summary>
    /// One normal for each point: the mean of the normals its corners have or, while the mesh has none, of its faces'
    /// normals, each weighted by the angle the face has there, so that how a face is cut does not count.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>
    /// A direction of length 1 for each point; zero for a point without a face that has an area, and where its faces' normals
    /// cancel out.
    /// </returns>
    public static Vector3[] ByPoint(PolygonMesh mesh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        return [.. PointNormals(mesh, cancellationToken).Select(normal => normal.ToSingle())];
    }

    /// <summary>
    /// Lets each normal of the step's materials take in those of the points its edges lead to, as often as the step says,
    /// so that creases and coarse faces shade as one gently bent surface. Points at one place are taken as one when they
    /// face the same way, so the two sheets of a doubled leaf keep their own sides. Other points keep their normal. Where the
    /// faces at a point cancel out, as on a card with two sides, each corner gets its own face's.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="step">How often, and which materials.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh with normals; nothing else of it changes.</returns>
    public static PolygonMesh Even(PolygonMesh mesh, EvenNormalsStep step, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Passes, 1, nameof(step));
        mesh.Check();
        Double3[] own = step.Rounded
            ? [.. AsStored(mesh, true, cancellationToken).Select(normal => new Double3(normal))]
            : PointNormals(mesh, cancellationToken);
        int[] corners = mesh.Corners.ToArray();
        bool[] soft = SoftPoints(mesh, corners, step.Materials);
        int[] group = Groups(mesh.Points.Span, own, soft, cancellationToken);
        FaceGraph graph = FaceGraph.Of(corners, mesh.Sizes.ToArray(), own.Length, cancellationToken);
        (int A, int B)[] edges =
        [
            .. graph.EdgeEnds.Where(edge => soft[edge.A] && soft[edge.B] && Double3.Dot(own[edge.A], own[edge.B]) > 0),
        ];

        var normals = new Double3[own.Length];
        for (int i = 0; i < own.Length; i++)
        {
            if (soft[i])
                normals[group[i]] += own[i];
        }

        for (int pass = 0; pass < step.Passes; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Double3[] evened = [.. normals];
            foreach ((int a, int b) in edges)
            {
                evened[group[a]] += normals[group[b]];
                evened[group[b]] += normals[group[a]];
            }

            for (int i = 0; i < evened.Length; i++)
                normals[i] = evened[i].Unit();
        }

        Double3[] wanted = [.. own];
        for (int i = 0; i < own.Length; i++)
        {
            if (soft[i])
                wanted[i] = normals[group[i]];
        }

        Vector3[] made = [.. wanted.Select(normal => normal.ToSingle())];
        Vector3[] byCorner = step.Rounded
            ? NormalRounding.Round(graph, mesh.Points.Span, made, cancellationToken)
            : [.. corners.Select(point => made[point])];
        ForCornersWithout(
            mesh,
            corner => byCorner[corner] == default,
            (corner, normal) => byCorner[corner] = normal,
            cancellationToken
        );
        return mesh.With(normals: byCorner);
    }

    /// <summary>
    /// Gives the mesh new normals: smooth where two faces meet at no more than the step's angle, and an edge where they meet
    /// at more, or where an edge has not just two faces that lie the same way round. A corner gets the mean of the faces
    /// that hang together there, each by the angle it has at the point.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="step">The angle, and the marked faces over which all is smooth.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh with normals; nothing else of it changes.</returns>
    public static PolygonMesh Smooth(PolygonMesh mesh, SmoothStep step, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(step);
        mesh.Check();
        (ReadOnlyMemory<bool> Faces, PolygonOver Sides)[] over = [.. step.Over.Select(one => (mesh.Marked(one.Key), one.Value))];
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        FaceGraph graph = FaceGraph.Of(mesh.Corners.ToArray(), mesh.Sizes.ToArray(), points.Length, cancellationToken);
        var faces = new Double3[graph.Sizes.Length];
        int[] seen = new int[graph.EdgeEnds.Count];
        Array.Fill(seen, -1);
        bool[] parted = new bool[seen.Length];
        double least = Math.Cos(double.DegreesToRadians(step.Angle));
        int first = 0;
        for (int face = 0; face < faces.Length; first += graph.Sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            faces[face] = FaceNormal(graph.Corners.AsSpan(first, graph.Sizes[face]), points);
            for (int corner = first; corner < first + graph.Sizes[face]; corner++)
            {
                int edge = graph.Edge[corner];
                int other = seen[edge];
                seen[edge] = face;
                if (other < 0 || graph.IsBorder(edge))
                    continue;
                // A face without area looks no way, and parts nothing.
                bool isSharp =
                    faces[face] != default && faces[other] != default && Double3.Dot(faces[face], faces[other]) < least;
                foreach ((ReadOnlyMemory<bool> marked, PolygonOver sides) in over)
                {
                    (bool a, bool b) = (marked.Span[face], marked.Span[other]);
                    isSharp &= !(sides == PolygonOver.Both ? a && b : a || b);
                }

                parted[edge] = isSharp;
            }
        }

        int[] fans = graph.Fans(cancellationToken, parted);
        var sums = new Double3[fans.Length];
        first = 0;
        for (int face = 0; face < faces.Length; first += graph.Sizes[face++])
        {
            ReadOnlySpan<int> own = graph.Corners.AsSpan(first, graph.Sizes[face]);
            for (int i = 0; i < own.Length; i++)
                sums[fans[first + i]] += faces[face] * AngleAt(own, i, points);
        }

        var normals = new Vector3[fans.Length];
        for (int corner = 0; corner < normals.Length; corner++)
            normals[corner] = sums[fans[corner]].Unit().ToSingle();
        ForCornersWithout(
            mesh,
            corner => normals[corner] == default,
            (corner, normal) => normals[corner] = normal,
            cancellationToken
        );
        return mesh.With(normals: normals);
    }

    /// <summary>The angle a face has at one of its corners.</summary>
    internal static double AngleAt(ReadOnlySpan<int> face, int corner, ReadOnlySpan<Vector3> points)
    {
        var at = new Double3(points[face[corner]]);
        Double3 back = (new Double3(points[face[(corner + face.Length - 1) % face.Length]]) - at).Unit();
        Double3 on = (new Double3(points[face[(corner + 1) % face.Length]]) - at).Unit();
        return Math.Acos(Math.Clamp(Double3.Dot(back, on), -1, 1));
    }

    /// <summary>Gives the corners that lack a normal the one of their face; zero where that has no area.</summary>
    internal static void ForCornersWithout(
        PolygonMesh mesh,
        Func<int, bool> lacks,
        Action<int, Vector3> give,
        CancellationToken cancellationToken
    )
    {
        int first = 0;
        for (int face = 0; face < mesh.Sizes.Length; first += mesh.Sizes.Span[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Vector3? normal = null;
            for (int corner = first; corner < first + mesh.Sizes.Span[face]; corner++)
            {
                if (!lacks(corner))
                    continue;
                normal ??= FaceNormal(mesh.Corners.Span[first..(first + mesh.Sizes.Span[face])], mesh.Points.Span).ToSingle();
                give(corner, normal.Value);
            }
        }
    }

    /// <summary>
    /// One normal for each point, to the last digit as programs reckon them that keep normals rounded; also what such a
    /// program is left with where normals cancel out, unless <paramref name="dropRest"/> makes that zero.
    /// </summary>
    internal static Vector3[] AsStored(PolygonMesh mesh, bool dropRest, CancellationToken cancellationToken) =>
        SingleNormals.OfPoints(
            mesh.Points.Span,
            mesh.Corners.Span,
            mesh.Sizes.Span,
            mesh.Normals.Span,
            dropRest,
            cancellationToken
        );

    private static Double3[] PointNormals(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        ReadOnlySpan<int> sizes = mesh.Sizes.Span;
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        ReadOnlySpan<Vector3> given = mesh.Normals.Span;
        var normals = new Double3[points.Length];
        double[] weights = new double[points.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<int> own = corners.Slice(first, sizes[face]);
            Double3 normal = given.IsEmpty ? FaceNormal(own, points) : default;
            for (int i = 0; i < own.Length; i++)
            {
                if (!given.IsEmpty)
                    normal = new Double3(given[first + i]);
                double angle = AngleAt(own, i, points);
                normals[own[i]] += normal * angle;
                weights[own[i]] += angle;
            }
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] =
                Math.Sqrt(Double3.Dot(normals[i], normals[i])) <= weights[i] * SingleNormals.Rest ? default : normals[i].Unit();
        return normals;
    }

    /// <summary>The direction a face looks, whether it is flat or not; zero without an area.</summary>
    internal static Double3 FaceNormal(ReadOnlySpan<int> face, ReadOnlySpan<Vector3> points)
    {
        // Against its first corner, so that a small face far from the middle loses no digits.
        var origin = new Double3(points[face[0]]);
        Double3 sum = default;
        for (int i = 1; i < face.Length - 1; i++)
            sum += Double3.Cross(new Double3(points[face[i]]) - origin, new Double3(points[face[i + 1]]) - origin);
        return sum.Unit();
    }

    private static bool[] SoftPoints(PolygonMesh mesh, int[] corners, IReadOnlyList<string> materials)
    {
        bool[] takesPart = [.. mesh.Materials.Select(material => materials.Contains(material.Name))];
        bool[] soft = new bool[mesh.Points.Length];
        int corner = 0;
        for (int face = 0; face < mesh.Sizes.Length; face++)
        {
            for (int end = corner + mesh.Sizes.Span[face]; corner < end; corner++)
                soft[corners[corner]] |= takesPart[mesh.MaterialOf(face)];
        }

        return soft;
    }

    /// <summary>For each point the first at its place that faces the same way; itself when there is none before it.</summary>
    private static int[] Groups(ReadOnlySpan<Vector3> points, Double3[] own, bool[] soft, CancellationToken cancellationToken)
    {
        int[] group = new int[points.Length];
        var places = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < group.Length; i++)
        {
            if ((i & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            group[i] = i;
            // One without a direction faces the same way as no other.
            if (!soft[i] || own[i] == default)
                continue;
            (long, long, long) place = (Cell(points[i].X), Cell(points[i].Y), Cell(points[i].Z));
            if (!places.TryGetValue(place, out List<int>? here))
                places.Add(place, here = []);
            int joined = here.FindIndex(other => Double3.Dot(own[i], own[other]) > 0);
            if (joined >= 0)
                group[i] = here[joined];
            else
                here.Add(i);
        }

        return group;

        static long Cell(float value) => (long)Math.Round(value / SamePlace);
    }
}

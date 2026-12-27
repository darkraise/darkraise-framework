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
    /// <returns>A direction of length 1 for each point; zero for a point without a face that has an area.</returns>
    public static Vector3[] ByPoint(PolygonMesh mesh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        return Narrow(PointNormals(mesh, cancellationToken));
    }

    /// <summary>
    /// Lets each normal of the step's materials take in those of the points its edges lead to, as often as the step says,
    /// so that creases and coarse faces shade as one gently bent surface. Points at one place are taken as one when they
    /// face the same way, so the two sheets of a doubled leaf keep their own sides. Other points keep their normal.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="step">How often, and which materials.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh with normals; nothing else of it changes.</returns>
    public static PolygonMesh Even(PolygonMesh mesh, EvenNormalsStep step, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(step);
        mesh.Check();
        Double3[] own = PointNormals(mesh, cancellationToken);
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

        for (int i = 0; i < own.Length; i++)
        {
            if (soft[i])
                own[i] = normals[group[i]];
        }

        return WithNormals(mesh, Narrow(own), corners);
    }

    /// <summary>The mesh with the normal of its point at every corner.</summary>
    internal static PolygonMesh WithNormals(PolygonMesh mesh, Vector3[] byPoint, ReadOnlySpan<int> corners)
    {
        var normals = new Vector3[corners.Length];
        for (int i = 0; i < normals.Length; i++)
            normals[i] = byPoint[corners[i]];
        return new PolygonMesh
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            FaceMaterials = mesh.FaceMaterials,
            Uvs = mesh.Uvs,
            Colours = mesh.Colours,
            Normals = normals,
            Marks = mesh.Marks,
            Nodes = mesh.Nodes,
        };
    }

    private static Double3[] PointNormals(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        ReadOnlySpan<int> sizes = mesh.Sizes.Span;
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        ReadOnlySpan<Vector3> given = mesh.Normals.Span;
        var normals = new Double3[points.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<int> own = corners.Slice(first, sizes[face]);
            if (given.Length > 0)
            {
                for (int i = 0; i < own.Length; i++)
                    normals[own[i]] += new Double3(given[first + i]);
                continue;
            }

            Double3 normal = FaceNormal(own, points);
            for (int i = 0; i < own.Length; i++)
            {
                var at = new Double3(points[own[i]]);
                Double3 back = (new Double3(points[own[(i + own.Length - 1) % own.Length]]) - at).Unit();
                Double3 on = (new Double3(points[own[(i + 1) % own.Length]]) - at).Unit();
                normals[own[i]] += normal * Math.Acos(Math.Clamp(Double3.Dot(back, on), -1, 1));
            }
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] = normals[i].Unit();
        return normals;
    }

    /// <summary>The direction a face looks, whether it is flat or not; zero without an area.</summary>
    private static Double3 FaceNormal(ReadOnlySpan<int> face, ReadOnlySpan<Vector3> points)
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
            if (!soft[i])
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

    private static Vector3[] Narrow(Double3[] values) => [.. values.Select(value => value.ToSingle())];
}

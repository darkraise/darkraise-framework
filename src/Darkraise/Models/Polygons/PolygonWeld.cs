using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Joins the points of a <see cref="PolygonMesh"/> that lie close together.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonWeld
{
    /// <summary>The smallest share but 0 that is taken, so that a cell's number stays far within a whole number.</summary>
    public const float LeastShare = 1e-6f;

    /// <summary>The largest share: past it hardly a shape is left.</summary>
    public const float LargestShare = 0.1f;

    public static PolygonMesh Weld(PolygonMesh mesh, WeldStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.Check();
        cancellationToken.ThrowIfCancellationRequested();
        if (step.Bare)
            mesh = mesh.Bare();
        int[] stands = Join(mesh, step.Share * mesh.Largest(), cancellationToken);
        if (step.Middle)
            mesh = mesh.With(points: Middles(mesh.Points.Span, stands, cancellationToken));
        return Rebuilt(mesh.With(skin: mesh.Skin?.Joined(stands)), stands, cancellationToken);
    }

    /// <summary>The points, each that others stand with in the middle of their places; a place counts once.</summary>
    private static Vector3[] Middles(ReadOnlySpan<Vector3> points, int[] stands, CancellationToken cancellationToken)
    {
        var places = new Dictionary<int, List<Vector3>>();
        for (int i = 0; i < stands.Length; i++)
        {
            if (stands[i] != i && points[i] != points[stands[i]])
                places.TryAdd(stands[i], [points[stands[i]]]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        Vector3[] moved = points.ToArray();
        var counted = new HashSet<(int, Vector3)>();
        foreach ((int point, List<Vector3> all) in places)
            counted.Add((point, all[0]));
        for (int i = 0; i < stands.Length; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (places.TryGetValue(stands[i], out List<Vector3>? all) && counted.Add((stands[i], points[i])))
                all.Add(points[i]);
        }

        foreach ((int point, List<Vector3> all) in places)
        {
            // Against the first, so that points far out lose no digits.
            Double3 off = default;
            foreach (Vector3 place in all)
                off += new Double3(place) - new Double3(all[0]);
            moved[point] = (new Double3(all[0]) + (off * (1.0 / all.Count))).ToSingle();
        }

        return moved;
    }

    /// <summary>
    /// For each point the first one it now stands with: the nearest within reach of those that stay, and a point stays
    /// when none that stays is within its reach.
    /// </summary>
    internal static int[] Join(PolygonMesh mesh, float reach, CancellationToken cancellationToken)
    {
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        int[] stands = new int[points.Length];
        if (!(reach > 0))
        {
            var places = new Dictionary<Vector3, int>(points.Length);
            for (int i = 0; i < stands.Length; i++)
                stands[i] = places.TryAdd(points[i], i) ? i : places[points[i]];
            return stands;
        }

        Vector3 from = mesh.Bounds().From;
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (int i = 0; i < stands.Length; i++)
        {
            if ((i & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Vector3 cell = (points[i] - from) / reach;
            var (x, y, z) = ((int)cell.X, (int)cell.Y, (int)cell.Z);
            int nearest = -1;
            float distance = float.PositiveInfinity;
            for (int around = 0; around < 27; around++)
            {
                if (
                    !cells.TryGetValue(
                        (x + (around % 3) - 1, y + (around / 3 % 3) - 1, z + (around / 9) - 1),
                        out List<int>? there
                    )
                )
                    continue;
                foreach (int other in there)
                {
                    float off = Vector3.Distance(points[other], points[i]);
                    if (off <= reach && (off < distance || (off == distance && other < nearest)))
                        (nearest, distance) = (other, off);
                }
            }

            stands[i] = nearest < 0 ? i : nearest;
            if (nearest < 0)
            {
                ref List<int>? mine = ref CollectionsMarshal.GetValueRefOrAddDefault(cells, (x, y, z), out _);
                (mine ??= []).Add(i);
            }
        }

        return stands;
    }

    /// <summary>The faces on the points they now stand on, without those that fell together and without the second of two on the same points.</summary>
    private static PolygonMesh Rebuilt(PolygonMesh mesh, int[] stands, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> all = mesh.Corners.Span;
        ReadOnlySpan<int> sizes = mesh.Sizes.Span;
        var kept = new FacesMade(all.Length);
        var face = new List<int>();
        var place = new List<Vector3>();
        var cut = new List<int>();
        var seen = new HashSet<FaceKey>();
        int first = 0;
        for (int f = 0; f < sizes.Length; first += sizes[f++])
        {
            if ((f & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            face.Clear();
            for (int corner = first; corner < first + sizes[f]; corner++)
            {
                if (face.Count == 0 || PointOf(all, face[^1]) != PointOf(all, corner))
                    face.Add(corner);
            }

            while (face.Count > 1 && PointOf(all, face[0]) == PointOf(all, face[^1]))
                face.RemoveAt(face.Count - 1);
            if (face.Count < 3)
                continue;
            if (Distinct(all, CollectionsMarshal.AsSpan(face)))
            {
                Add(all, CollectionsMarshal.AsSpan(face), f);
                continue;
            }

            // It touches itself now: its triangles are faces of their own.
            place.Clear();
            cut.Clear();
            foreach (int corner in face)
                place.Add(mesh.Points.Span[PointOf(all, corner)]);
            PolygonMesh.Cut(CollectionsMarshal.AsSpan(place), cut);
            for (int t = 0; t < cut.Count; t += 3)
            {
                ReadOnlySpan<int> triangle = [face[cut[t]], face[cut[t + 1]], face[cut[t + 2]]];
                if (Distinct(all, triangle))
                    Add(all, triangle, f);
            }
        }

        if (kept.Count == 0)
            throw new MalformedFileException("every face falls together: the points are joined too far apart");
        return kept.Of(mesh, stands);

        int PointOf(ReadOnlySpan<int> corners, int corner) => stands[corners[corner]];

        bool Distinct(ReadOnlySpan<int> corners, ReadOnlySpan<int> of)
        {
            if (of.Length > 16)
            {
                // Each against each would take minutes for a face of a million corners.
                var points = new HashSet<int>(of.Length);
                foreach (int corner in of)
                {
                    if (!points.Add(PointOf(corners, corner)))
                        return false;
                }

                return true;
            }

            for (int i = 1; i < of.Length; i++)
            {
                for (int k = 0; k < i; k++)
                {
                    if (PointOf(corners, of[i]) == PointOf(corners, of[k]))
                        return false;
                }
            }

            return true;
        }

        void Add(ReadOnlySpan<int> corners, ReadOnlySpan<int> of, int from)
        {
            int[] on = new int[of.Length];
            for (int i = 0; i < on.Length; i++)
                on[i] = PointOf(corners, of[i]);
            Array.Sort(on);
            if (seen.Add(new FaceKey(on)))
                kept.Add(of, from);
        }
    }

    /// <summary>The points a face stands on, sorted.</summary>
    private readonly struct FaceKey(int[] points) : IEquatable<FaceKey>
    {
        private readonly int[] _points = points;

        public bool Equals(FaceKey other) => _points.AsSpan().SequenceEqual(other._points);

        public override bool Equals(object? obj) => obj is FaceKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.AddBytes(MemoryMarshal.AsBytes<int>(_points));
            return hash.ToHashCode();
        }
    }
}

/// <summary>Faces put together from the corners of a mesh, for <see cref="PolygonMesh.Take"/>.</summary>
[Experimental("DRMODEL001")]
internal sealed class FacesMade(int corners)
{
    private readonly List<int> _corners = new(corners);
    private readonly List<int> _sizes = new(corners / 3);
    private readonly List<int> _faces = new(corners / 3);

    public int Count => _sizes.Count;

    /// <summary>Adds a face of these corners, with the material and the marks of a face of the mesh.</summary>
    public void Add(ReadOnlySpan<int> corners, int face)
    {
        _corners.AddRange(corners);
        _sizes.Add(corners.Length);
        _faces.Add(face);
    }

    /// <summary>The mesh of these faces.</summary>
    /// <param name="mesh">The mesh they are made of.</param>
    /// <param name="stands">For each point of it the one that stands for it now, or null when each stands for itself.</param>
    public PolygonMesh Of(PolygonMesh mesh, int[]? stands = null) =>
        mesh.Take(
            CollectionsMarshal.AsSpan(_corners),
            [.. _sizes],
            CollectionsMarshal.AsSpan(_faces),
            stands is null ? null : [.. _corners.Select(corner => stands[mesh.Corners.Span[corner]])]
        );
}

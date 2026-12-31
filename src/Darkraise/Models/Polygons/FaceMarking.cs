using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Does <see cref="CutStep"/> and <see cref="MarkStep"/>.</summary>
[Experimental("DRMODEL001")]
internal static class FaceMarking
{
    /// <summary>The most rectangles in a step, a bit for each.</summary>
    internal const int MostRects = 64;

    public static PolygonMesh Cut(PolygonMesh mesh, CutStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ulong[] rects = RectsOf(mesh, step.Rects, cancellationToken);
        int[] piece = mesh.PieceOfPoints(out int pieces);
        ulong[] all = new ulong[pieces];
        Array.Fill(all, ulong.MaxValue);
        int corner = 0;
        for (int face = 0; face < rects.Length; corner += mesh.Sizes.Span[face++])
            all[piece[mesh.Corners.Span[corner]]] &= rects[face];
        return mesh.Without([.. piece.Select(at => all[at] != 0)], cancellationToken);
    }

    public static PolygonMesh Mark(PolygonMesh mesh, MarkStep step, PolygonLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Marks.Any(mark => mark.Name == step.As))
            throw new MalformedFileException($"another mark is named '{step.As}' already");
        if (mesh.Marks.Count >= limits.MaxMarks)
            throw new ModelLimitExceededException($"{mesh.Marks.Count + 1} marks are asked for, allowed are {limits.MaxMarks}");
        bool[] faces = new bool[mesh.Sizes.Length];
        Array.Fill(faces, true);
        if (step.Bones.Count > 0)
            ByBones(mesh, step, faces, cancellationToken);
        if (step.Rects.Count > 0)
        {
            ulong[] rects = RectsOf(mesh, step.Rects, cancellationToken);
            for (int face = 0; face < faces.Length; face++)
                faces[face] &= rects[face] != 0;
        }

        bool[] may =
        [
            .. mesh.Materials.Select(material =>
                (step.Materials.Count == 0 || step.Materials.Contains(material.Name)) && !step.Without.Contains(material.Name)
            ),
        ];
        for (int face = 0; face < faces.Length; face++)
            faces[face] &= may[mesh.MaterialOf(face)];
        return mesh.With(marks: [.. mesh.Marks, new PolygonMark(step.As, faces)]);
    }

    private static void ByBones(PolygonMesh mesh, MarkStep step, bool[] faces, CancellationToken cancellationToken)
    {
        PolygonSkin skin = mesh.Skin ?? throw new MalformedFileException(PolygonSkin.None);
        int[] asked = [.. step.Bones.Select(skin.Number)];
        bool[] counts = step.Below ? skin.Under(asked, PolygonSkin.ParentsFirst(skin.Bones)) : new bool[skin.Bones.Count];
        foreach (int bone in asked)
            counts[bone] = true;
        double[] of = new double[mesh.Points.Length];
        for (int point = 0; point < of.Length; point++)
        {
            if ((point & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            float most = 0;
            foreach ((int bone, float weight) in PolygonSkin.Of(skin.Weights.Span[point]))
            {
                if (step.By == PolygonFaceRule.Share)
                    of[point] += counts[bone] ? weight : 0;
                else if (weight > most)
                    (most, of[point]) = (weight, counts[bone] ? 1 : 0);
            }
        }

        int corner = 0;
        for (int face = 0; face < faces.Length; face++)
        {
            int size = mesh.Sizes.Span[face];
            double sum = 0;
            for (int end = corner + size; corner < end; corner++)
                sum += of[mesh.Corners.Span[corner]];
            faces[face] &= step.By == PolygonFaceRule.Share ? sum > 0.5 * size : sum == size;
        }
    }

    /// <summary>For each face a bit for every rectangle that all its corners lie in.</summary>
    private static ulong[] RectsOf(PolygonMesh mesh, IReadOnlyList<PolygonRect> rects, CancellationToken cancellationToken)
    {
        if (mesh.Uvs.Count == 0)
            throw new MalformedFileException("the mesh has no UV layer for the rectangles to lie on");
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rects.Count, MostRects, nameof(rects));
        ReadOnlySpan<Vector2> uvs = mesh.Uvs[0].Values.Span;
        ulong[] inside = new ulong[mesh.Sizes.Length];
        int corner = 0;
        for (int face = 0; face < inside.Length; face++)
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ulong all = ulong.MaxValue;
            for (int end = corner + mesh.Sizes.Span[face]; corner < end; corner++)
            {
                ulong here = 0;
                for (int i = 0; i < rects.Count; i++)
                    here |= rects[i].Holds(uvs[corner]) ? 1UL << i : 0;
                all &= here;
            }

            inside[face] = all;
        }

        return inside;
    }
}

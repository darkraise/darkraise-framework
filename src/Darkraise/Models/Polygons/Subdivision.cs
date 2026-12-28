using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Models.Polygons;

/// <summary>Rounds a <see cref="PolygonMesh"/> by Catmull-Clark subdivision.</summary>
[Experimental("DRMODEL001")]
public static class Subdivision
{
    // Past so many corners of a face, or faces round a point, the points come from the masks: to follow each back to the
    // mesh's own, as PatchSurface does, takes the square of that number for every such fan.
    private const int LargestFan = 128;

    /// <summary>
    /// Makes a square of each corner of each face, as often as the step says, with the points on the surface that endless
    /// levels would reach. Borders bend smoothly, and the corner of a sheet, which one face has alone, stays where it is. An
    /// edge whose faces make no surface, being three or turned against each other, stays straight with its points.
    /// UV layers are rounded like the mesh inside and stay straight at their borders, a seam and a fold among them; colours
    /// run straight between corners; materials and marks go with their faces. Normals are dropped, for the old ones no
    /// longer fit.
    /// </summary>
    /// <param name="mesh">The mesh.</param>
    /// <param name="step">How often, and which UV layers are held within 0 to 1 afterwards.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The rounded mesh: the old points first, then one for each edge, then one for each face.</returns>
    /// <exception cref="ModelLimitExceededException">The rounded mesh would have more points or corners than allowed.</exception>
    public static PolygonMesh Soften(
        PolygonMesh mesh,
        SoftenStep step,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.RefuseBones();
        ArgumentNullException.ThrowIfNull(step);
        limits ??= PolygonLimits.Default;
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Levels, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Levels, limits.MaxLevels, nameof(step));
        mesh.Check();
        limits.CheckPoints((long)mesh.Corners.Length << (2 * step.Levels), "corners after softening");

        int[] corners = mesh.Corners.ToArray();
        int[] sizes = mesh.Sizes.ToArray();
        var places = SmoothSheet.Of(
            FaceGraph.Of(corners, sizes, mesh.Points.Length, cancellationToken),
            Widen<Vector3>(mesh.Points.Span),
            3,
            straightBorders: false,
            cancellationToken
        );
        SmoothSheet[] uvs = [.. mesh.Uvs.Select(layer => UvSheet(layer.Values.Span, corners, sizes, cancellationToken))];
        Vector3[]? exact =
            step.Levels == 1 && HasSmallFans(places.Graph) ? OnPatches(mesh, places, uvs, cancellationToken) : null;
        double[][] colours = [.. mesh.Colours.Select(layer => Widen<Vector4>(layer.Values.Span))];
        int[] faceOf = [.. Enumerable.Range(0, sizes.Length)];
        for (int level = 1; level <= step.Levels; level++)
        {
            limits.CheckPoints(places.RefinedPoints, "points after softening");
            for (int i = 0; i < colours.Length; i++)
                colours[i] = Between(places, colours[i], cancellationToken);
            faceOf = [.. FacesOfCorners(places.Graph.Sizes, faceOf)];
            bool last = level == step.Levels;
            places = places.Refine(last, cancellationToken);
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = uvs[i].Refine(last, cancellationToken);
        }

        return new PolygonMesh
        {
            Name = mesh.Name,
            Points = exact ?? Narrow<Vector3>(places.Values),
            Sizes = places.Graph.Sizes,
            Corners = places.Graph.Corners,
            Materials = mesh.Materials,
            FaceMaterials = mesh.FaceMaterials.Length == 0 ? default : Take(mesh.FaceMaterials.Span, faceOf),
            Uvs = [.. mesh.Uvs.Select((layer, i) => layer with { Values = ByCorner(uvs[i], step.Clamp.Contains(layer.Name)) })],
            Colours = [.. mesh.Colours.Select((layer, i) => layer with { Values = Narrow<Vector4>(colours[i]) })],
            Marks = [.. mesh.Marks.Select(mark => mark with { Faces = Take(mark.Faces.Span, faceOf) })],
            Nodes = mesh.Nodes,
        };
    }

    private static bool HasSmallFans(FaceGraph graph)
    {
        int[] facesAt = new int[graph.PointCount];
        foreach (int point in graph.Corners)
            facesAt[point]++;
        return graph.Sizes.All(size => size <= LargestFan) && facesAt.All(faces => faces <= LargestFan);
    }

    /// <summary>
    /// The points after one level, to the last bit as other programs have them. More levels at once are asked for where the
    /// shape alone counts, and get it from the masks.
    /// </summary>
    private static Vector3[] OnPatches(
        PolygonMesh mesh,
        SmoothSheet places,
        SmoothSheet[] uvs,
        CancellationToken cancellationToken
    )
    {
        bool[] odd = new bool[places.Graph.PointCount];
        foreach (FaceGraph layer in uvs.Select(uv => uv.Graph))
            MarkOdd(places.Graph, layer, odd);
        return PatchSurface.AfterOneLevel(places.Graph, mesh.Points.Span, places.Kinds, odd, cancellationToken);
    }

    /// <summary>
    /// Marks the points at which a UV layer has a border and still two faces that hang together: the patches of such a layer
    /// need finer levels there, and the mesh is refined along with it.
    /// </summary>
    private static void MarkOdd(FaceGraph mesh, FaceGraph layer, bool[] odd)
    {
        bool[] atBorder = new bool[odd.Length];
        for (int corner = 0; corner < layer.Edge.Length; corner++)
        {
            if (!layer.IsBorder(layer.Edge[corner]))
                continue;
            (int a, int b) = mesh.EdgeEnds[mesh.Edge[corner]];
            atBorder[a] = atBorder[b] = true;
        }

        int[] facesAt = new int[layer.PointCount];
        foreach (int point in layer.Corners)
            facesAt[point]++;
        for (int corner = 0; corner < layer.Corners.Length; corner++)
        {
            int point = mesh.Corners[corner];
            odd[point] |= atBorder[point] && facesAt[layer.Corners[corner]] > 1;
        }
    }

    /// <summary>
    /// The points of a UV layer: corners at one point of the mesh with the same UV are one, but for faces that lie the other
    /// way round in the picture. Between those the layer is folded, and bending it across the fold would pull it out.
    /// </summary>
    private static SmoothSheet UvSheet(ReadOnlySpan<Vector2> uvs, int[] corners, int[] sizes, CancellationToken cancellationToken)
    {
        var known = new Dictionary<(int Point, Vector2 Uv, bool Turned), int>(corners.Length);
        var values = new List<double>();
        int[] points = new int[corners.Length];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            bool turned = IsTurned(uvs.Slice(first, sizes[face]));
            for (int corner = first; corner < first + sizes[face]; corner++)
            {
                (int, Vector2, bool) key = (corners[corner], uvs[corner], turned);
                if (!known.TryGetValue(key, out points[corner]))
                {
                    points[corner] = known.Count;
                    known.Add(key, points[corner]);
                    values.Add(uvs[corner].X);
                    values.Add(uvs[corner].Y);
                }
            }
        }

        return SmoothSheet.Of(
            FaceGraph.Of(points, sizes, known.Count, cancellationToken),
            [.. values],
            2,
            straightBorders: true,
            cancellationToken
        );
    }

    /// <summary>Whether a face lies clockwise in its picture; one without area counts as lying the usual way.</summary>
    private static bool IsTurned(ReadOnlySpan<Vector2> face)
    {
        // Summed in single precision, corner after corner: whether a sliver counts as turned hangs on the last bit.
        float area = 0;
        Vector2 a = face[^1];
        foreach (Vector2 b in face)
        {
            area += (a.X - b.X) * (a.Y + b.Y);
            a = b;
        }

        return area < 0;
    }

    /// <summary>One level of a colour layer: the corner, the middles of its two sides, and the mean of the face.</summary>
    private static double[] Between(SmoothSheet sheet, double[] colours, CancellationToken cancellationToken)
    {
        const int Width = 4;
        int[] sizes = sheet.Graph.Sizes;
        double[] refined = new double[colours.Length * 4];
        Span<double> mean = stackalloc double[Width];
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = sizes[face];
            mean.Clear();
            for (int i = 0; i < size * Width; i++)
                mean[i % Width] += colours[(first * Width) + i] / size;
            for (int place = 0; place < size; place++)
            {
                int corner = first + place;
                int next = first + ((place + 1) % size);
                int previous = first + ((place + size - 1) % size);
                for (int i = 0; i < 4; i++)
                {
                    for (int channel = 0; channel < Width; channel++)
                    {
                        double own = colours[(corner * Width) + channel];
                        refined[(((corner * 4) + i) * Width) + channel] = sheet.Side(corner, face, i) switch
                        {
                            0 => own,
                            1 => (own + colours[(next * Width) + channel]) / 2,
                            2 => mean[channel],
                            _ => (own + colours[(previous * Width) + channel]) / 2,
                        };
                    }
                }
            }
        }

        return refined;
    }

    /// <summary>For each square the next level makes, the face of the first mesh it comes from.</summary>
    private static IEnumerable<int> FacesOfCorners(int[] sizes, int[] faceOf)
    {
        for (int face = 0; face < sizes.Length; face++)
        for (int i = 0; i < sizes[face]; i++)
            yield return faceOf[face];
    }

    private static T[] Take<T>(ReadOnlySpan<T> values, int[] indices)
    {
        var taken = new T[indices.Length];
        for (int i = 0; i < taken.Length; i++)
            taken[i] = values[indices[i]];
        return taken;
    }

    private static Vector2[] ByCorner(SmoothSheet sheet, bool clamp)
    {
        int[] corners = sheet.Graph.Corners;
        var values = new Vector2[corners.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var uv = new Vector2((float)sheet.Values[corners[i] * 2], (float)sheet.Values[(corners[i] * 2) + 1]);
            values[i] = clamp ? Vector2.Clamp(uv, Vector2.Zero, Vector2.One) : uv;
        }

        return values;
    }

    private static double[] Widen<T>(ReadOnlySpan<T> values)
        where T : unmanaged
    {
        ReadOnlySpan<float> parts = MemoryMarshal.Cast<T, float>(values);
        double[] wide = new double[parts.Length];
        for (int i = 0; i < wide.Length; i++)
            wide[i] = parts[i];
        return wide;
    }

    private static T[] Narrow<T>(double[] values)
        where T : unmanaged
    {
        float[] parts = new float[values.Length];
        for (int i = 0; i < parts.Length; i++)
            parts[i] = (float)values[i];
        return MemoryMarshal.Cast<float, T>(parts).ToArray();
    }
}

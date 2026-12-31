using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Models.Polygons;

/// <summary>
/// What the corners of triangles hold beside their point (UVs, colours, normals) as rows of numbers, cut into the layers they
/// come from, so that two corners which share a point can be told to agree in one layer and not in another.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class CornerValues
{
    private readonly PolygonMesh _mesh;
    private readonly float[] _rows;
    private readonly int _width;

    /// <param name="mesh">The mesh the values come from.</param>
    /// <param name="corners">The mesh's corner that each row is of.</param>
    public CornerValues(PolygonMesh mesh, List<int> corners)
    {
        _mesh = mesh;
        var layers = new List<(int Start, int Width)>();
        int all = 0;
        foreach (PolygonLayer<Vector2> _ in mesh.Uvs)
            Take(2);
        foreach (PolygonLayer<Vector4> _ in mesh.Colours)
            Take(4);
        if (mesh.Normals.Length > 0)
            Take(3);
        _width = all;
        Layers = [.. layers];
        _rows = new float[checked(_width * corners.Count)];
        int layer = 0;
        foreach (PolygonLayer<Vector2> uv in mesh.Uvs)
            Fill(uv.Values.Span, layers[layer++].Start);
        foreach (PolygonLayer<Vector4> colour in mesh.Colours)
            Fill(colour.Values.Span, layers[layer++].Start);
        if (mesh.Normals.Length > 0)
            Fill(mesh.Normals.Span, layers[layer].Start);

        void Take(int width)
        {
            layers.Add((all, width));
            all += width;
        }

        void Fill<T>(ReadOnlySpan<T> values, int start)
            where T : unmanaged
        {
            int width = Marshal.SizeOf<T>() / sizeof(float);
            for (int row = 0; row < corners.Count; row++)
                MemoryMarshal.Cast<T, float>(values.Slice(corners[row], 1)).CopyTo(_rows.AsSpan((row * _width) + start, width));
        }
    }

    /// <summary>Where each layer starts in a row, and how many numbers it has.</summary>
    public (int Start, int Width)[] Layers { get; }

    /// <summary>What a corner has in a layer.</summary>
    public Span<float> Of(int corner, (int Start, int Width) layer) => _rows.AsSpan((corner * _width) + layer.Start, layer.Width);

    /// <summary>Whether two corners have the same place in every UV layer.</summary>
    public bool SameUvs(int one, int other) => Uvs(one).SequenceEqual(Uvs(other));

    private ReadOnlySpan<float> Uvs(int corner) => _rows.AsSpan(corner * _width, _mesh.Uvs.Count * 2);

    /// <summary>The mesh's layers for the corners that are left, in their order.</summary>
    public (PolygonLayer<Vector2>[] Uvs, PolygonLayer<Vector4>[] Colours, Vector3[] Normals) Pick(List<int> corners)
    {
        int layer = 0;
        PolygonLayer<Vector2>[] uvs = [.. _mesh.Uvs.Select(old => old with { Values = Read<Vector2>(Layers[layer++].Start) })];
        PolygonLayer<Vector4>[] colours =
        [
            .. _mesh.Colours.Select(old => old with { Values = Read<Vector4>(Layers[layer++].Start) }),
        ];
        Vector3[] normals = _mesh.Normals.Length == 0 ? [] : Read<Vector3>(Layers[layer].Start);
        for (int i = 0; i < normals.Length; i++)
            normals[i] = new Double3(normals[i]).Unit().ToSingle();
        return (uvs, colours, normals);

        T[] Read<T>(int start)
            where T : unmanaged
        {
            var values = new T[corners.Count];
            for (int i = 0; i < values.Length; i++)
                values[i] = MemoryMarshal.Read<T>(MemoryMarshal.AsBytes(_rows.AsSpan((corners[i] * _width) + start)));
            return values;
        }
    }
}

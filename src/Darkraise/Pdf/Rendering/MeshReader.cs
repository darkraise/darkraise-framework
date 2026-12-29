// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_meshstream.cpp, core/fpdfapi/render/cpdf_rendershading.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Reads the triangles or patches of a shading.</summary>
internal sealed class MeshReader
{
    private const int VertexBytes = 64;

    // What a square of a cut patch takes: two triangles, their rows and a corner.
    private const int SquareBytes = 96;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly PdfShading.FunctionColors _colors;
    private readonly Matrix3x2 _matrix;
    private readonly PdfWork _work;
    private readonly float[] _decode;
    private readonly float[] _values;
    private readonly int _flagBits;
    private readonly int _placeBits;
    private readonly int _colorBits;
    private long _at;

    private MeshReader(
        ReadOnlyMemory<byte> data,
        PdfDictionary dictionary,
        PdfShading.FunctionColors colors,
        Matrix3x2 matrix,
        float[] decode,
        PdfWork work
    )
    {
        (_data, _colors, _matrix, _decode, _work) = (data, colors, matrix, decode, work);
        _flagBits = dictionary.GetInt32("BitsPerFlag");
        _placeBits = dictionary.GetInt32("BitsPerCoordinate");
        _colorBits = dictionary.GetInt32("BitsPerComponent");
        _values = new float[colors.HasFunctions ? 1 : colors.Components];
    }

    private long BitsLeft => (8L * _data.Length) - _at;

    internal static Paint? Read(
        PdfStream stream,
        int type,
        PdfShading.FunctionColors colors,
        in Matrix3x2 matrix,
        PdfFile file,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        const int MaxComponents = 8,
            Lattice = 5;
        PdfDictionary dictionary = stream.Dictionary;
        int components = colors.HasFunctions ? 1 : colors.Components;
        if (
            dictionary.GetInt32("BitsPerCoordinate") is not (1 or 2 or 4 or 8 or 12 or 16 or 24 or 32)
            || dictionary.GetInt32("BitsPerComponent") is not (1 or 2 or 4 or 8 or 12 or 16)
            || (type != Lattice && dictionary.GetInt32("BitsPerFlag") is not (2 or 4 or 8))
            || colors.Components > MaxComponents
            || dictionary.GetArray("Decode") is not { } decode
            || decode.Count != 4 + (2 * components)
        )
        {
            return null;
        }

        ReadOnlyMemory<byte> data = stream.DecodeKnown(work, file.Limits.MaxStreamBytes, cancellationToken);
        var reader = new MeshReader(data, dictionary, colors, matrix, DrawingState.GetNumbers(decode), work);
        Paint? mesh = type switch
        {
            4 => reader.ReadTriangles(cancellationToken),
            Lattice => reader.ReadLattice(dictionary.GetInt32("VerticesPerRow"), cancellationToken),
            _ => reader.ReadPatches(type == 7 ? 16 : 12, cancellationToken),
        };
        return mesh is not null && colors.HasFunctions
            ? new PdfShading.StepsPaint(mesh, colors.GetSteps(reader._decode[4], reader._decode[5], 0, work))
            : mesh;
    }

    private MeshPaint? ReadTriangles(CancellationToken cancellationToken)
    {
        var vertices = new List<MeshVertex>();
        var triangles = new List<int>();
        Span<int> corners = stackalloc int[3];
        while (TryReadVertex(true, vertices, out int flag))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (flag == 0)
            {
                corners[0] = vertices.Count - 1;
                if (!TryReadVertex(true, vertices, out _) || !TryReadVertex(true, vertices, out _))
                    break;
                (corners[1], corners[2]) = (corners[0] + 1, corners[0] + 2);
            }
            else
            {
                if (flag == 1)
                    corners[0] = corners[1];
                corners[1] = corners[2];
                corners[2] = vertices.Count - 1;
            }

            triangles.AddRange(corners);
        }

        return triangles.Count == 0
            ? null
            : new MeshPaint(CollectionsMarshal.AsSpan(vertices), CollectionsMarshal.AsSpan(triangles));
    }

    private MeshPaint? ReadLattice(int columns, CancellationToken cancellationToken)
    {
        if (columns < 2)
            return null;
        var vertices = new List<MeshVertex>();
        while (TryReadVertex(false, vertices, out _))
            cancellationToken.ThrowIfCancellationRequested();
        int whole = vertices.Count - (vertices.Count % columns);
        return whole < 2 * columns ? null : MeshPaint.FromLattice(CollectionsMarshal.AsSpan(vertices)[..whole], columns);
    }

    private MeshPaint? ReadPatches(int count, CancellationToken cancellationToken)
    {
        const int Edge = 12,
            Corners = 4;
        var patches = new List<MeshPatch>();
        var points = new PointD[count];
        var colors = new Vector4[Corners];
        while (BitsLeft >= _flagBits)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int flag = (int)ReadBits(_flagBits) & 3,
                point = 0,
                color = 0;
            if (flag != 0)
            {
                PointD[] shared = [.. Enumerable.Range(0, Corners).Select(i => points[((flag * 3) + i) % Edge])];
                shared.CopyTo(points, 0);
                (colors[0], colors[1]) = (colors[flag], colors[(flag + 1) % Corners]);
                (point, color) = (4, 2);
            }

            for (; point < count && BitsLeft / 2 >= _placeBits; point++)
                points[point] = ReadPlace();
            for (; color < Corners && BitsLeft / _colorBits >= _values.Length; color++)
                colors[color] = ReadColor();
            if (point < count || color < Corners)
                break;
            _work.Charge(8 * VertexBytes);
            if (!Array.TrueForAll(points, IsFinite))
                continue;
            var patch = new MeshPatch(points, colors);
            _work.Charge((long)MeshPaint.CountSquares(patch) * SquareBytes);
            patches.Add(patch);
        }

        return patches.Count == 0 ? null : new MeshPaint(patches);
    }

    private static bool IsFinite(PointD point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private bool TryReadVertex(bool hasFlag, List<MeshVertex> vertices, out int flag)
    {
        flag = 0;
        if (hasFlag)
        {
            if (BitsLeft < _flagBits)
                return false;
            flag = (int)ReadBits(_flagBits) & 3;
        }

        if (BitsLeft / 2 < _placeBits)
            return false;
        PointD place = ReadPlace();
        if (BitsLeft / _colorBits < _values.Length || !IsFinite(place))
            return false;
        _work.Charge(VertexBytes);
        vertices.Add(new MeshVertex(place, ReadColor()));
        _at = (_at + 7) & ~7;
        return true;
    }

    private PointD ReadPlace()
    {
        var at = new Vector2(ReadNumber(_placeBits, 0), ReadNumber(_placeBits, 1));
        at = Vector2.Transform(at, _matrix);
        return new PointD(at.X, at.Y);
    }

    private Vector4 ReadColor()
    {
        for (int i = 0; i < _values.Length; i++)
            _values[i] = ReadNumber(_colorBits, 2 + i);
        if (!_colors.HasFunctions)
            return _colors.GetColor(_values);
        float low = _decode[4],
            high = _decode[5],
            place = low == high ? 0 : (_values[0] - low) / (high - low);
        return new Vector4(float.IsFinite(place) ? Math.Clamp(place, 0, 1) : 0, 0, 0, 1);
    }

    private float ReadNumber(int bits, int index)
    {
        float low = _decode[2 * index],
            high = _decode[(2 * index) + 1];
        return (float)(low + (ReadBits(bits) * (double)(high - low) / ((1L << bits) - 1)));
    }

    private uint ReadBits(int count)
    {
        ReadOnlySpan<byte> data = _data.Span;
        ulong value = 0;
        for (int left = count; left > 0; )
        {
            int inByte = 8 - (int)(_at & 7),
                taken = Math.Min(inByte, left),
                part = (data[(int)(_at >> 3)] >> (inByte - taken)) & ((1 << taken) - 1);
            value = (value << taken) | (uint)part;
            _at += taken;
            left -= taken;
        }

        return (uint)value;
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Painting;

/// <summary>
/// Works out the colour of every texel of a sheet: from the texel's middle its place on the figure and in its shape, and
/// there the part's colour and its layers over it.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class SheetColours
{
    private const float Middle = 0.5f;

    private readonly TextureLayout _layout;
    private readonly double _metresPerDot;
    private readonly double _groundRow;
    private readonly PaintedMesh[] _meshes;

    /// <summary>For every triangle the mesh it is of.</summary>
    private readonly int[] _meshOf;

    /// <summary>For every texel the share of its colour that was copied, up to 255; null when nothing can be.</summary>
    private readonly byte[]? _copied;

    /// <param name="file">The file of the figure.</param>
    /// <param name="figure">The figure, not painted yet.</param>
    /// <param name="layout">Its layout.</param>
    public SheetColours(FigureFile file, BuiltFigure figure, TextureLayout layout)
    {
        _layout = layout;
        (_metresPerDot, _groundRow) = (file.MetresPerDot, file.GroundRow);
        _meshes = new PaintedMesh[layout.Model.Meshes.Count];
        _meshOf = new int[layout.Model.Meshes.Sum(mesh => mesh.Primitives[0].Indices.Length / 3)];
        foreach (BuiltPart built in figure.Parts)
        {
            PartSpec part = file.Parts.First(part => part.Names.Contains(built.Name));
            int m = figure.Model.Nodes[built.Node].Mesh!.Value;
            MeshPrimitive mesh = layout.Model.Meshes[m].Primitives[0];
            Vector4 linear = part.Material.BaseColorFactor;
            _meshes[m] = new PaintedMesh(
                mesh.Positions,
                mesh.TexCoords[0],
                mesh.TexCoords[1],
                mesh.Indices,
                layout.FirstTriangles[m][0],
                new Vector3(SrgbEncoding.Encode(linear.X), SrgbEncoding.Encode(linear.Y), SrgbEncoding.Encode(linear.Z)),
                [.. part.Paint.Layers],
                IsMirrored: part.Names[0] != built.Name
            );
            _meshOf.AsSpan(layout.FirstTriangles[m][0], mesh.Indices.Length / 3).Fill(m);
        }

        if (_meshes.Any(mesh => mesh.Layers.Any(layer => layer.IsCopied)))
            _copied = new byte[layout.Owners.Length];
    }

    /// <summary>The colours: red, green and blue of every texel that belongs to a triangle, row by row.</summary>
    public byte[] Paint(CancellationToken cancellationToken)
    {
        int size = _layout.Size;
        var colours = new byte[size * size * 3];
        Parallel.For(
            0,
            size,
            new ParallelOptions { CancellationToken = cancellationToken },
            y =>
            {
                for (int x = 0; x < size; x++)
                {
                    int at = (y * size) + x;
                    if (_layout.Owners[at] is not (>= 0 and int triangle))
                        continue;
                    (Vector3 colour, double copied) = ColourAt(x, y, triangle);
                    for (int c = 0; c < 3; c++)
                        colours[(at * 3) + c] = (byte)(Math.Clamp(colour[c], 0, 255) + 0.5f);
                    if (_copied is not null)
                        _copied[at] = (byte)((copied * 255) + 0.5);
                }
            }
        );
        return colours;
    }

    /// <summary>
    /// The share of the figure's surface whose colour was copied, after <see cref="Paint"/>: each triangle counts by its
    /// area, however large its place on the sheet is.
    /// </summary>
    public double CopiedShare()
    {
        if (_copied is null)
            return 0;
        var sums = new long[_meshOf.Length];
        var counts = new int[_meshOf.Length];
        for (int at = 0; at < _copied.Length; at++)
        {
            if (_layout.Owners[at] is not (>= 0 and int triangle))
                continue;
            sums[triangle] += _copied[at];
            counts[triangle]++;
        }

        (double copied, double all) = (0, 0);
        for (int t = 0; t < counts.Length; t++)
        {
            if (counts[t] == 0)
                continue;
            (Vector3 a, Vector3 b, Vector3 c) = _meshes[_meshOf[t]].CornersOf(t);
            double area = Vector3.Cross(b - a, c - a).Length();
            all += area;
            copied += area * sums[t] / (counts[t] * 255.0);
        }

        return all > 0 ? copied / all : 0;
    }

    private (Vector3 Colour, double Copied) ColourAt(int x, int y, int triangle)
    {
        PaintedMesh mesh = _meshes[_meshOf[triangle]];
        if (mesh.Layers.Length == 0)
            return (mesh.Colour, 0);
        PaintPoint point = PointAt(mesh, x, y, triangle);
        Vector3 colour = mesh.Colour;
        double copied = 0;
        foreach (PaintLayer layer in mesh.Layers)
        {
            (Vector3 over, double share) = layer.At(point);
            colour += ((over * 255) - colour) * (float)share;
            copied += ((layer.IsCopied ? 1 : 0) - copied) * share;
        }

        return (colour, copied);
    }

    /// <summary>The place under the middle of a texel.</summary>
    private PaintPoint PointAt(in PaintedMesh mesh, int x, int y, int triangle)
    {
        ReadOnlySpan<uint> corners = mesh.Indices.Span.Slice((triangle - mesh.First) * 3, 3);
        (int a, int b, int c) = ((int)corners[0], (int)corners[1], (int)corners[2]);
        ReadOnlySpan<Vector2> laid = mesh.Laid.Span;
        Vector2 middle = new Vector2(x + 0.5f, y + 0.5f) / _layout.Size;
        (Vector2 ab, Vector2 ac, Vector2 to) = (laid[b] - laid[a], laid[c] - laid[a], middle - laid[a]);
        double area = Cross(ab, ac);
        double second = area == 0 ? 0 : Math.Clamp(Cross(to, ac) / area, 0, 1);
        double third = area == 0 ? 0 : Math.Clamp(Cross(ab, to) / area, 0, 1 - second);
        double first = 1 - second - third;

        ReadOnlySpan<Vector3> positions = mesh.Positions.Span;
        FigurePlace place = FigurePlace.Of(
            (positions[a] * (float)first) + (positions[b] * (float)second) + (positions[c] * (float)third),
            _metresPerDot,
            _groundRow
        );
        ReadOnlySpan<Vector2> places = mesh.Places.Span;
        (Vector2 atA, Vector2 atB, Vector2 atC) = (places[a], places[b], places[c]);
        double along = (atA.Y * first) + (atB.Y * second) + (atC.Y * third);
        // A lid is a fan round a middle at 0.5: only the two points at its rim say how far round a place lies.
        bool isLid = atA.Y == atB.Y && atB.Y == atC.Y && atC.X == Middle && atA.X != Middle && atB.X != Middle;
        double across =
            isLid && first + second > 0
                ? ((atA.X * first) + (atB.X * second)) / (first + second)
                : (atA.X * first) + (atB.X * second) + (atC.X * third);
        return new PaintPoint(new Spot(mesh.IsMirrored ? -place.X : place.X, place.Y, place.Row), along, across);
    }

    private static double Cross(Vector2 a, Vector2 b) => ((double)a.X * b.Y) - ((double)a.Y * b.X);

    /// <summary>A part's mesh with what it is painted with.</summary>
    /// <param name="Positions">Its points.</param>
    /// <param name="Laid">Their places on the sheet.</param>
    /// <param name="Places">Their places in their shape.</param>
    /// <param name="Indices">The corners of its triangles.</param>
    /// <param name="First">The number of its first triangle.</param>
    /// <param name="Colour">The part's colour, from 0 to 255.</param>
    /// <param name="Layers">The layers over it.</param>
    /// <param name="IsMirrored">Whether a mirror made it: its layers were typed for the other side.</param>
    private readonly record struct PaintedMesh(
        ReadOnlyMemory<Vector3> Positions,
        ReadOnlyMemory<Vector2> Laid,
        ReadOnlyMemory<Vector2> Places,
        ReadOnlyMemory<uint> Indices,
        int First,
        Vector3 Colour,
        PaintLayer[] Layers,
        bool IsMirrored
    )
    {
        public (Vector3 A, Vector3 B, Vector3 C) CornersOf(int triangle)
        {
            ReadOnlySpan<uint> corners = Indices.Span.Slice((triangle - First) * 3, 3);
            ReadOnlySpan<Vector3> points = Positions.Span;
            return (points[(int)corners[0]], points[(int)corners[1]], points[(int)corners[2]]);
        }
    }
}

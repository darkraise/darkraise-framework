using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Painting;

/// <summary>
/// Works out the colour of every texel of a sheet: from the texel's middle its place on the figure and in its shape, and
/// there the part's colour, its layers over it, and the corner shade over all.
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

    private readonly FigureFile _file;

    /// <summary>For every texel the share of its colour that was copied, up to 255; null when nothing can be.</summary>
    private readonly byte[]? _copied;

    /// <summary>The same for the shade of folds that pictures show.</summary>
    private readonly byte[]? _creased;

    /// <summary>How open each place is; null when no part has a shade.</summary>
    private readonly CornerShade? _shade;

    /// <param name="file">The file of the figure.</param>
    /// <param name="figure">The figure, not painted yet.</param>
    /// <param name="layout">Its layout.</param>
    /// <param name="parallel">Stops the work, and on how many threads it is done.</param>
    public SheetColours(FigureFile file, BuiltFigure figure, TextureLayout layout, ParallelOptions parallel)
    {
        (_layout, _file) = (layout, file);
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
                mesh.Normals,
                mesh.TexCoords[0],
                mesh.TexCoords[1],
                mesh.Indices,
                layout.FirstTriangles[m][0],
                new Vector3(SrgbEncoding.Encode(linear.X), SrgbEncoding.Encode(linear.Y), SrgbEncoding.Encode(linear.Z)),
                [.. part.Paint.Layers],
                (part.Paint.Shade ?? file.Paint.Shade).In(file.MetresPerDot),
                1 / (layout.TexelsPerMetre * file.MetresPerDot * part.Paint.Detail),
                IsMirrored: part.Names[0] != built.Name
            );
            _meshOf.AsSpan(layout.FirstTriangles[m][0], mesh.Indices.Length / 3).Fill(m);
        }

        if (_meshes.Any(mesh => mesh.Layers.Any(layer => layer.IsCopied)))
            _copied = new byte[layout.Owners.Length];
        if (_meshes.Any(mesh => mesh.Layers.Any(layer => layer.IsCreases)))
            _creased = new byte[layout.Owners.Length];
        if (_meshes.Any(mesh => !mesh.Shade.IsNone))
            _shade = new CornerShade(layout, _meshes, _meshOf, file.MetresPerDot, parallel);
    }

    /// <summary>The colours: red, green and blue of every texel that belongs to a triangle, row by row.</summary>
    public byte[] Paint(ParallelOptions parallel)
    {
        for (int m = 0; m < _meshes.Length; m++)
        {
            PaintedMesh mesh = _meshes[m];
            _meshes[m] = mesh with { Layers = [.. mesh.Layers.Select(layer => layer.For(_file, mesh, parallel))] };
        }

        int size = _layout.Size;
        var colours = new byte[size * size * 3];
        Parallel.For(
            0,
            size,
            parallel,
            y =>
            {
                for (int x = 0; x < size; x++)
                {
                    int at = (y * size) + x;
                    if (_layout.Owners[at] is not (>= 0 and int triangle))
                        continue;
                    (Vector3 colour, double copied, double creased) = ColourAt(x, y, triangle);
                    if (_shade is not null)
                        colour = _shade.Over(colour, x, y, _meshes[_meshOf[triangle]].Shade);
                    for (int c = 0; c < 3; c++)
                        colours[(at * 3) + c] = (byte)(Math.Clamp(colour[c], 0, 255) + 0.5f);
                    if (_copied is not null)
                        _copied[at] = (byte)((copied * 255) + 0.5);
                    if (_creased is not null)
                        _creased[at] = (byte)((creased * 255) + 0.5);
                }
            }
        );
        return colours;
    }

    /// <summary>
    /// The share of the figure's surface whose colour was copied, after <see cref="Paint"/>: each triangle counts by its
    /// area, however large its place on the sheet is.
    /// </summary>
    public double CopiedShare() => ShareOf(_copied);

    /// <summary>The share of the figure's surface that is shade of folds, counted the same way.</summary>
    public double CreasedShare() => ShareOf(_creased);

    private double ShareOf(byte[]? shares)
    {
        if (shares is null)
            return 0;
        var sums = new long[_meshOf.Length];
        var counts = new int[_meshOf.Length];
        for (int at = 0; at < shares.Length; at++)
        {
            if (_layout.Owners[at] is not (>= 0 and int triangle))
                continue;
            sums[triangle] += shares[at];
            counts[triangle]++;
        }

        (double part, double all) = (0, 0);
        for (int t = 0; t < counts.Length; t++)
        {
            if (counts[t] == 0)
                continue;
            (Vector3 a, Vector3 b, Vector3 c) = _meshes[_meshOf[t]].CornersOf(t);
            double area = Vector3.Cross(b - a, c - a).Length();
            all += area;
            part += area * sums[t] / (counts[t] * 255.0);
        }

        return all > 0 ? part / all : 0;
    }

    private (Vector3 Colour, double Copied, double Creased) ColourAt(int x, int y, int triangle)
    {
        PaintedMesh mesh = _meshes[_meshOf[triangle]];
        if (mesh.Layers.Length == 0)
            return (mesh.Colour, 0, 0);
        PaintPoint point = PointAt(mesh, x, y, triangle);
        Vector3 colour = mesh.Colour;
        (double copied, double creased) = (0, 0);
        foreach (PaintLayer layer in mesh.Layers)
        {
            (Vector3 over, double share) = layer.At(point);
            colour += ((over * 255) - colour) * (float)share;
            copied += ((layer.IsCopied ? 1 : 0) - copied) * share;
            creased += ((layer.IsCreases ? 1 : 0) - creased) * share;
        }

        return (colour, copied, creased);
    }

    /// <summary>The place under the middle of a texel.</summary>
    private PaintPoint PointAt(in PaintedMesh mesh, int x, int y, int triangle)
    {
        (int a, int b, int c) = mesh.PointsOf(triangle);
        (double first, double second, double third) = mesh.WeightsAt(x, y, triangle, _layout.Size);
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
        ReadOnlySpan<Vector3> normals = mesh.Normals.Span;
        Vector3 facing = EditTools.SafeNormalize(
            (normals[a] * (float)first) + (normals[b] * (float)second) + (normals[c] * (float)third),
            normals[a]
        );
        return new PaintPoint(
            new Spot(mesh.IsMirrored ? -place.X : place.X, place.Y, place.Row),
            along,
            across,
            new Spot(facing.X, -facing.Z, -facing.Y),
            mesh.IsMirrored,
            mesh.SideOfTexel
        );
    }
}

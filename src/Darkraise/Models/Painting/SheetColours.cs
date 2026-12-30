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

    /// <summary>The same two shares for the triangles that own no texel, from 0 to 255.</summary>
    private readonly (byte Copied, byte Creased)[] _unseen;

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
                IsMirrored: part.Names[0] != built.Name,
                new Lazy<MeshSurfaceIndex>(() => MeshSurfaceIndex.Build(mesh.Positions, mesh.Indices))
            );
            _meshOf.AsSpan(layout.FirstTriangles[m][0], mesh.Indices.Length / 3).Fill(m);
        }

        _unseen = new (byte, byte)[_meshOf.Length];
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
            var layers = new PaintLayer[mesh.Layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                parallel.CancellationToken.ThrowIfCancellationRequested();
                layers[i] = mesh.Layers[i].For(_file, mesh, parallel);
            }

            _meshes[m] = mesh with { Layers = layers };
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
        if (_copied is not null || _creased is not null)
            LookAtTheUnseen(parallel);
        return colours;
    }

    /// <summary>
    /// A triangle too small for a texel of its own shows no colour, but it is surface all the same: its shares are those
    /// of its middle.
    /// </summary>
    private void LookAtTheUnseen(ParallelOptions parallel)
    {
        bool[] isSeen = new bool[_meshOf.Length];
        foreach (int owner in _layout.Owners)
            if (owner >= 0)
                isSeen[owner] = true;
        Parallel.For(
            0,
            isSeen.Length,
            parallel,
            t =>
            {
                if (isSeen[t] || _meshes[_meshOf[t]].Layers.Length == 0)
                    return;
                PaintedMesh mesh = _meshes[_meshOf[t]];
                (_, double copied, double creased) = ColourAt(mesh, PointAt(mesh, t, (1 / 3.0, 1 / 3.0, 1 / 3.0)));
                _unseen[t] = ((byte)((copied * 255) + 0.5), (byte)((creased * 255) + 0.5));
            }
        );
    }

    /// <summary>
    /// The share of the figure's surface whose colour was copied, after <see cref="Paint"/>: each triangle counts by its
    /// area, however large its place on the sheet is.
    /// </summary>
    public double CopiedShare() => ShareOf(_copied, unseen => unseen.Copied);

    /// <summary>The share of the figure's surface that is shade of folds, counted the same way.</summary>
    public double CreasedShare() => ShareOf(_creased, unseen => unseen.Creased);

    private double ShareOf(byte[]? shares, Func<(byte Copied, byte Creased), byte> ofUnseen)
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
                (sums[t], counts[t]) = (ofUnseen(_unseen[t]), 1);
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
        return mesh.Layers.Length == 0
            ? (mesh.Colour, 0, 0)
            : ColourAt(mesh, PointAt(mesh, triangle, mesh.WeightsAt(x, y, triangle, _layout.Size)));
    }

    private static (Vector3 Colour, double Copied, double Creased) ColourAt(in PaintedMesh mesh, in PaintPoint point)
    {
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

    /// <summary>
    /// How far through its row a place lies, from the corners of its triangle and how much of each is in it. A lid is a fan
    /// round a middle at 0.5: there only the two points at its rim say how far round a place lies. The middle is the last
    /// corner of a triangle, or the second when a mirror or the way a shape runs has turned the skin round.
    /// </summary>
    private static double AcrossOf((Vector2 At, double Of) a, (Vector2 At, double Of) b, (Vector2 At, double Of) c)
    {
        if (a.At.Y == b.At.Y && b.At.Y == c.At.Y && a.At.X != Middle)
        {
            if (b.At.X == Middle && c.At.X != Middle)
                (b, c) = (c, b);
            if (c.At.X == Middle && b.At.X != Middle && a.Of + b.Of > 0)
                return ((a.At.X * a.Of) + (b.At.X * b.Of)) / (a.Of + b.Of);
        }

        return (a.At.X * a.Of) + (b.At.X * b.Of) + (c.At.X * c.Of);
    }

    /// <summary>The place in a triangle that has so much of each of its corners.</summary>
    private PaintPoint PointAt(in PaintedMesh mesh, int triangle, (double A, double B, double C) weights)
    {
        (int a, int b, int c) = mesh.PointsOf(triangle);
        (double first, double second, double third) = weights;
        ReadOnlySpan<Vector3> positions = mesh.Positions.Span;
        FigurePlace place = FigurePlace.Of(
            (positions[a] * (float)first) + (positions[b] * (float)second) + (positions[c] * (float)third),
            _metresPerDot,
            _groundRow
        );
        ReadOnlySpan<Vector2> places = mesh.Places.Span;
        (Vector2 atA, Vector2 atB, Vector2 atC) = (places[a], places[b], places[c]);
        double along = (atA.Y * first) + (atB.Y * second) + (atC.Y * third);
        double across = AcrossOf((atA, first), (atB, second), (atC, third));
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

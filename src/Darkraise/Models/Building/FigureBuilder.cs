using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;

namespace Darkraise.Models.Building;

/// <summary>Makes the model of a <see cref="FigureFile"/>. The same file gives the same model, bit for bit.</summary>
[Experimental("DRMODEL001")]
public static class FigureBuilder
{
    /// <summary>Builds a figure.</summary>
    /// <param name="file">The figure.</param>
    /// <param name="only">The name of one part to build alone, or null for all but the guides.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The figure's model, in metres, its up +Y and its front +Z, with what each part is made of.</returns>
    /// <exception cref="ModelLimitExceededException">A melted skin came out past <see cref="BuildLimits.MaxPoints"/>.</exception>
    /// <exception cref="MalformedFileException">
    /// A part lies on nothing, looked at from the side it names, or shrinks to nothing; the message names the place.
    /// </exception>
    /// <exception cref="ArgumentException">The figure has no part <paramref name="only"/>; the message names the nearest.</exception>
    public static BuiltFigure Build(FigureFile file, string? only = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (only is not null && !file.PartNames.Contains(only))
            throw new ArgumentException(
                $"the figure has no part '{only}'; the nearest is '{FileNode.Nearest(only, [.. file.PartNames])}'"
            );

        var nodes = new List<ModelNode>();
        var meshes = new List<ModelMesh>();
        var materials = new List<ModelMaterial>();
        var parts = new List<BuiltPart>();
        var others = new Others(file.Parts);
        HashSet<string> rawGuides = RawGuides(file.Parts);
        foreach (PartSpec part in file.Parts)
        {
            if (only is null ? part.IsGuide : !part.Names.Contains(only))
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            int material = materials.FindIndex(known => known with { Name = part.Material.Name } == part.Material);
            if (material < 0)
            {
                material = materials.Count;
                materials.Add(part.Material);
            }

            Surface surface = part.Skin.Thicken(others.OuterOf(part, cancellationToken), others, cancellationToken);
            for (int side = 0; side < part.Names.Count; side++)
            {
                string name = part.Names[side];
                if (only is not null && name != only)
                    continue;
                MeshPrimitive mesh = SurfaceMesh.Of(
                    side == 0 ? surface : surface.Mirror(),
                    file.MetresPerDot,
                    file.GroundRow,
                    material,
                    cancellationToken
                );
                if (IsNothing(mesh, file.MetresPerDot))
                    throw new MalformedFileException($"{part.Place}: '{name}' shrinks to nothing: it needs a length and a width");
                parts.Add(new BuiltPart(name, nodes.Count + 1, mesh.Indices.Length / 3, part.Numbers, IsRaw(part, rawGuides)));
                nodes.Add(
                    new ModelNode
                    {
                        Name = name,
                        Parent = 0,
                        Mesh = meshes.Count,
                    }
                );
                meshes.Add(new ModelMesh { Name = name, Primitives = [mesh] });
            }
        }

        nodes.Insert(0, new ModelNode { Name = file.Name, Children = [.. Enumerable.Range(1, nodes.Count)] });
        return new BuiltFigure
        {
            Model = new Model
            {
                Nodes = nodes,
                SceneRoots = [0],
                Meshes = meshes,
                Materials = materials,
            },
            Places = [.. meshes.Select(mesh => mesh.Primitives[0].TexCoords[0])],
            Parts = parts,
            Guides =
            [
                .. file
                    .Parts.Where(part => only is null && part.IsGuide)
                    .SelectMany(part =>
                        part.Names.Select(name => new BuiltPart(name, -1, 0, part.Numbers, rawGuides.Contains(name)))
                    ),
            ],
            Numbers = file.Numbers,
            PaintNumbers = file.PaintNumbers,
            RigNumbers = file.RigNumbers,
        };
    }

    /// <summary>The guides whose points were typed, or that lie on such a guide: they stand before what lies on them.</summary>
    private static HashSet<string> RawGuides(IReadOnlyList<PartSpec> parts)
    {
        var raw = new HashSet<string>();
        foreach (PartSpec part in parts)
            if (part.IsGuide && IsRaw(part, raw))
                raw.UnionWith(part.Names);
        return raw;
    }

    /// <summary>What lies on typed points takes its form from them, so it is as raw as they are.</summary>
    private static bool IsRaw(PartSpec part, HashSet<string> rawGuides) =>
        part.Skin.Shape.IsRaw || part.Skin.Needs.Any(other => rawGuides.Contains(other.Name));

    /// <summary>Whether a mesh has no triangle, or none that a thousandth of a dot would show.</summary>
    private static bool IsNothing(MeshPrimitive mesh, double metresPerDot)
    {
        if (mesh.Indices.IsEmpty)
            return true;
        (Vector3 least, Vector3 most) = (mesh.Positions.Span[0], mesh.Positions.Span[0]);
        foreach (Vector3 place in mesh.Positions.Span)
            (least, most) = (Vector3.Min(least, place), Vector3.Max(most, place));
        return (most - least).Length() < 0.001 * metresPerDot;
    }
}

/// <summary>A figure's model and what it was made of.</summary>
[Experimental("DRMODEL001")]
public sealed record BuiltFigure
{
    /// <summary>
    /// The model: a node for each part under one root. Its one texture coordinate set holds each point's place on
    /// <see cref="Sheet"/>, and as long as the figure is not painted its place in its shape, as <see cref="Places"/> does.
    /// </summary>
    public required Model Model { get; init; }

    /// <summary>
    /// For each mesh of the model each point's place in its shape: x how far round or through its row, y how far down, both
    /// from 0 to 1.
    /// </summary>
    public required IReadOnlyList<ReadOnlyMemory<Vector2>> Places { get; init; }

    /// <summary>The picture its colours are on, or null when it is not painted.</summary>
    public PaintedSheet? Sheet { get; init; }

    /// <summary>The parts, in the order of the file.</summary>
    public required IReadOnlyList<BuiltPart> Parts { get; init; }

    /// <summary>
    /// The guides, which other parts lie on and which are not in the model: their node is -1 and they have no triangles.
    /// Empty when one part was built alone.
    /// </summary>
    public required IReadOnlyList<BuiltPart> Guides { get; init; }

    /// <summary>Its bones, each behind the one it hangs on; empty until <see cref="Rigging.FigureRig.Bind"/> gave it them.</summary>
    public IReadOnlyList<BuiltBone> Bones { get; init; } = [];

    /// <summary>The numbers typed in the whole file, <see cref="PaintNumbers"/> and <see cref="RigNumbers"/> left out.</summary>
    public required int Numbers { get; init; }

    /// <summary>The numbers typed for paint.</summary>
    public required int PaintNumbers { get; init; }

    /// <summary>The numbers typed for the bones, for how the parts follow them, and for the walk.</summary>
    public required int RigNumbers { get; init; }

    /// <summary>The triangles of all parts.</summary>
    public int Triangles => Parts.Sum(part => part.Triangles);

    /// <summary>The share of the triangles that come from raw points, from 0 to 1.</summary>
    public double RawShare => Triangles == 0 ? 0 : (double)Parts.Sum(part => part.IsRaw ? part.Triangles : 0) / Triangles;
}

/// <summary>One bone of a <see cref="BuiltFigure"/>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Node">Its node's index in the model.</param>
[Experimental("DRMODEL001")]
public sealed record BuiltBone(string Name, int Node);

/// <summary>One part of a <see cref="BuiltFigure"/>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Node">Its node's index in the model.</param>
/// <param name="Triangles">Its triangles.</param>
/// <param name="Numbers">The numbers typed for its shape; the two parts of a mirror share theirs.</param>
/// <param name="IsRaw">
/// Whether it is raw input: a grid, outlines that have hardly more points than were typed, or what lies on a raw guide.
/// </param>
[Experimental("DRMODEL001")]
public sealed record BuiltPart(string Name, int Node, int Triangles, int Numbers, bool IsRaw);

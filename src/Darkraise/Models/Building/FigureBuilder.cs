using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging;
using Darkraise.Models.Comparing;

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
    /// <exception cref="MalformedFileException">A part lies on nothing, looked at from the side it names; the message names the place.</exception>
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
        foreach (PartSpec part in file.Parts)
        {
            if (only is null ? part.IsGuide : !part.Names.Contains(only))
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            int material = materials.FindIndex(known => known.BaseColorFactor == part.Material.BaseColorFactor);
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
                parts.Add(new BuiltPart(name, nodes.Count + 1, mesh.Indices.Length / 3, part.Numbers, part.Skin.Shape.IsRaw));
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
            Parts = parts,
            Numbers = file.Numbers,
        };
    }
}

/// <summary>A figure's model and what it was made of.</summary>
[Experimental("DRMODEL001")]
public sealed class BuiltFigure
{
    /// <summary>
    /// The model: a node for each part under one root. The first texture coordinate set holds each point's place in its
    /// shape: x how far round or through its row, y how far down, both from 0 to 1.
    /// </summary>
    public required Model Model { get; init; }

    /// <summary>The parts, in the order of the file.</summary>
    public required IReadOnlyList<BuiltPart> Parts { get; init; }

    /// <summary>The numbers typed in the whole file.</summary>
    public required int Numbers { get; init; }

    /// <summary>The triangles of all parts.</summary>
    public int Triangles => Parts.Sum(part => part.Triangles);

    /// <summary>The share of the triangles that come from raw points, from 0 to 1.</summary>
    public double RawShare => Triangles == 0 ? 0 : (double)Parts.Sum(part => part.IsRaw ? part.Triangles : 0) / Triangles;
}

/// <summary>One part of a <see cref="BuiltFigure"/>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Node">Its node's index in the model.</param>
/// <param name="Triangles">Its triangles.</param>
/// <param name="Numbers">The numbers typed for it; the two parts of a mirror share theirs.</param>
/// <param name="IsRaw">Whether it is raw input: a grid, or outlines that have hardly more points than were typed.</param>
[Experimental("DRMODEL001")]
public sealed record BuiltPart(string Name, int Node, int Triangles, int Numbers, bool IsRaw);

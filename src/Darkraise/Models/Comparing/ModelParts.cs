using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Comparing;

/// <summary>The parts of a model: the nodes that draw a mesh, by the names a person knows them by.</summary>
[Experimental("DRMODEL001")]
public static class ModelParts
{
    /// <summary>The parts <paramref name="model"/> draws, in the order of its scene.</summary>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The parts; two may have the same name.</returns>
    public static IReadOnlyList<ModelPart> Of(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        return
        [
            .. ModelScene
                .Instances(model, cancellationToken)
                .Select(instance => new ModelPart(
                    GreyModel.NameOf(model, instance.Node),
                    instance.Node,
                    instance.Mesh.Primitives.Sum(primitive => primitive.Indices.Length / 3)
                )),
        ];
    }

    /// <summary>The model with only the parts of one name; every node keeps its place, and all else is shared with <paramref name="model"/>.</summary>
    /// <param name="model">The model.</param>
    /// <param name="name">The name, as <see cref="Of"/> gives it.</param>
    /// <returns>The model, which draws nothing when no part has the name.</returns>
    public static Model Only(Model model, string name)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(name);
        return new Model
        {
            Nodes =
            [
                .. model.Nodes.Select(
                    (node, n) =>
                        new ModelNode
                        {
                            Name = node.Name,
                            Parent = node.Parent,
                            Children = node.Children,
                            LocalTransform = node.LocalTransform,
                            Rest = node.Rest,
                            Skin = node.Skin,
                            Mesh = node.Mesh is not null && GreyModel.NameOf(model, n) == name ? node.Mesh : null,
                        }
                ),
            ],
            SceneRoots = model.SceneRoots,
            Meshes = model.Meshes,
            Materials = model.Materials,
            Textures = model.Textures,
            Images = model.Images,
            Skins = model.Skins,
            Animations = model.Animations,
            Report = model.Report,
        };
    }
}

/// <summary>One part of a model.</summary>
/// <param name="Name">The node's name, else its mesh's, else its number.</param>
/// <param name="Node">The node's index in <see cref="Model.Nodes"/>.</param>
/// <param name="Triangles">Its triangles.</param>
[Experimental("DRMODEL001")]
public sealed record ModelPart(string Name, int Node, int Triangles);

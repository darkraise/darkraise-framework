using System.Numerics;

namespace Darkraise.Models;

/// <summary>One node of a model's hierarchy: a transform relative to its parent, and optionally a mesh it places.</summary>
public sealed class ModelNode
{
    /// <summary>The node's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The parent's index, or -1 for a node without a parent.</summary>
    public int Parent { get; init; } = -1;

    /// <summary>The children's indices.</summary>
    public IReadOnlyList<int> Children { get; init; } = [];

    /// <summary>The transform from the node's space to its parent's, for row vectors.</summary>
    public Matrix4x4 LocalTransform { get; init; } = Matrix4x4.Identity;

    /// <summary>The index of the mesh the node places, or null.</summary>
    public int? Mesh { get; init; }

    /// <summary>
    /// The transform's translation, rotation and scale, which animation channels replace; null when the file gave a
    /// matrix, which no channel may move.
    /// </summary>
    public NodeTransform? Rest { get; init; }

    /// <summary>The index of the skin that deforms the node's mesh, or null.</summary>
    public int? Skin { get; init; }
}

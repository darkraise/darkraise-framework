using System.Numerics;

namespace Darkraise.Models;

/// <summary>
/// A loaded 3D model: a node hierarchy whose nodes place meshes, the meshes' materials, their textures and the
/// textures' encoded images, with a report of what the reader skipped. Indices between these lists are positions in
/// them.
/// </summary>
public sealed class Model
{
    /// <summary>Every node of the model.</summary>
    public IReadOnlyList<ModelNode> Nodes { get; init; } = [];

    /// <summary>The nodes of the shown scene that have no parent.</summary>
    public IReadOnlyList<int> SceneRoots { get; init; } = [];

    /// <summary>Every mesh of the model; nodes refer to them by index.</summary>
    public IReadOnlyList<ModelMesh> Meshes { get; init; } = [];

    /// <summary>Every material; primitives refer to them by index.</summary>
    public IReadOnlyList<ModelMaterial> Materials { get; init; } = [];

    /// <summary>Every texture; material slots refer to them by index.</summary>
    public IReadOnlyList<ModelTexture> Textures { get; init; } = [];

    /// <summary>Every image; textures refer to them by index.</summary>
    public IReadOnlyList<ModelImage> Images { get; init; } = [];

    /// <summary>Every skin; nodes refer to them by index.</summary>
    public IReadOnlyList<ModelSkin> Skins { get; init; } = [];

    /// <summary>Every animation clip.</summary>
    public IReadOnlyList<ModelAnimation> Animations { get; init; } = [];

    /// <summary>What the reader skipped or ignored, and why.</summary>
    public ModelLoadReport Report { get; init; } = ModelLoadReport.Empty;

    /// <summary>The transform from <paramref name="node"/>'s space to the model's space: its local transform, then each ancestor's.</summary>
    /// <param name="node">The node's index.</param>
    /// <returns>The node's world transform, for row vectors (<see cref="Vector3.Transform(Vector3, Matrix4x4)"/>).</returns>
    public Matrix4x4 WorldTransform(int node)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(node);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(node, Nodes.Count);
        Matrix4x4 world = Nodes[node].LocalTransform;
        for (int parent = Nodes[node].Parent; parent >= 0; parent = Nodes[parent].Parent)
        {
            world *= Nodes[parent].LocalTransform;
        }

        return world;
    }
}

using System.Numerics;

namespace Darkraise.Models;

/// <summary>A mesh: one or more primitives, each drawn with its own material.</summary>
public sealed class ModelMesh
{
    /// <summary>The mesh's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The mesh's primitives.</summary>
    public IReadOnlyList<MeshPrimitive> Primitives { get; init; } = [];

    /// <summary>
    /// The names of the mesh's morph targets, one per target of its primitives, or empty when the file names none.
    /// </summary>
    public IReadOnlyList<string> TargetNames { get; init; } = [];

    /// <summary>The morph targets' weights at rest, one per target, or empty for all zero.</summary>
    public IReadOnlyList<float> Weights { get; init; } = [];

    /// <summary>The number of morph targets: every primitive of a mesh has the same number.</summary>
    public int TargetCount => Primitives.Count == 0 ? 0 : Primitives[0].Targets.Count;

    /// <summary>The index of the morph target with a name, or -1.</summary>
    public int TargetIndex(string name)
    {
        for (int i = 0; i < TargetNames.Count; i++)
        {
            if (string.Equals(TargetNames[i], name, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }
}

/// <summary>
/// One triangle list with its vertex attributes. Every attribute present has one element per position; an absent one
/// is empty.
/// </summary>
public sealed class MeshPrimitive
{
    /// <summary>The vertex positions.</summary>
    public ReadOnlyMemory<Vector3> Positions { get; init; }

    /// <summary>The vertex normals, or empty.</summary>
    public ReadOnlyMemory<Vector3> Normals { get; init; }

    /// <summary>The vertex tangents (XYZ, and W the bitangent's sign), or empty.</summary>
    public ReadOnlyMemory<Vector4> Tangents { get; init; }

    /// <summary>The texture coordinate sets, set 0 first; (0, 0) is the image's top-left corner, as in glTF.</summary>
    public IReadOnlyList<ReadOnlyMemory<Vector2>> TexCoords { get; init; } = [];

    /// <summary>The vertex colours (linear RGBA, alpha 1 when the file has none), or empty.</summary>
    public ReadOnlyMemory<Vector4> Colors { get; init; }

    /// <summary>The vertices' joint influences, or empty when the primitive is not skinned.</summary>
    public ReadOnlyMemory<JointInfluences> Influences { get; init; }

    /// <summary>Three vertex indices per triangle, each less than the number of positions.</summary>
    public ReadOnlyMemory<uint> Indices { get; init; }

    /// <summary>The material's index, or null for the default material.</summary>
    public int? Material { get; init; }

    /// <summary>The primitive's morph targets (blend shapes), in the mesh's target order, or empty.</summary>
    public IReadOnlyList<MorphTarget> Targets { get; init; } = [];
}

/// <summary>
/// One morph target of a primitive: what is added to each vertex at weight 1. Every attribute present has one element
/// per position; an absent one is empty and leaves that attribute as it is.
/// </summary>
public sealed class MorphTarget
{
    /// <summary>What is added to each position.</summary>
    public ReadOnlyMemory<Vector3> PositionDeltas { get; init; }

    /// <summary>What is added to each normal before it is normalized again, or empty.</summary>
    public ReadOnlyMemory<Vector3> NormalDeltas { get; init; }

    /// <summary>What is added to each tangent's XYZ, or empty.</summary>
    public ReadOnlyMemory<Vector3> TangentDeltas { get; init; }
}

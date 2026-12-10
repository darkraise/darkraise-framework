using System.Numerics;

namespace Darkraise.Models;

/// <summary>A mesh: one or more primitives, each drawn with its own material.</summary>
public sealed class ModelMesh
{
    /// <summary>The mesh's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The mesh's primitives.</summary>
    public IReadOnlyList<MeshPrimitive> Primitives { get; init; } = [];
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
}

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>Copies of a model without its colours. They share the vertices with it and stand in its rest pose.</summary>
[Experimental("DRMODEL001")]
internal static class GreyModel
{
    /// <summary>The whole model in one dull grey, both sides of every triangle seen.</summary>
    public static Model Of(Model model) =>
        Copy(
            model,
            [
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.43f, 0.43f, 0.43f, 1),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.62f,
                    DoubleSided = true,
                },
            ],
            _ => 0
        );

    /// <summary>
    /// Every drawn node in a colour of its own, which <see cref="PartAt"/> turns back into the node's place in
    /// <paramref name="parts"/>, counted from 1.
    /// </summary>
    public static Model Numbered(Model model, out IReadOnlyList<int> parts)
    {
        int[] nodes = [.. ModelScene.Instances(model).Select(instance => instance.Node)];
        var place = new int[model.Nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
            place[nodes[i]] = i;
        parts = nodes;
        return Copy(
            model,
            [
                .. Enumerable
                    .Range(1, nodes.Length)
                    .Select(number => new ModelMaterial
                    {
                        BaseColorFactor = new Vector4(
                            SrgbEncoding.Decode((byte)(number >> 16)),
                            SrgbEncoding.Decode((byte)(number >> 8)),
                            SrgbEncoding.Decode((byte)number),
                            1
                        ),
                        DoubleSided = true,
                    }),
            ],
            node => place[node]
        );
    }

    /// <summary>The number of the part a <see cref="Imaging.Pixels.PixelFormat.Bgra8"/> pixel shows, 0 for none.</summary>
    public static int PartAt(ReadOnlySpan<byte> bgra) => bgra[3] == 0 ? 0 : (bgra[2] << 16) | (bgra[1] << 8) | bgra[0];

    /// <summary>The name a person knows a node by: its own, else its mesh's, else its number.</summary>
    public static string NameOf(Model model, int node)
    {
        ModelNode owner = model.Nodes[node];
        if (!string.IsNullOrEmpty(owner.Name))
            return owner.Name;
        string? mesh = owner.Mesh is int index && (uint)index < (uint)model.Meshes.Count ? model.Meshes[index].Name : null;
        return string.IsNullOrEmpty(mesh) ? $"node {node}" : mesh;
    }

    private static Model Copy(Model model, IReadOnlyList<ModelMaterial> materials, Func<int, int> materialOf)
    {
        var meshes = new List<ModelMesh>();
        var nodes = new ModelNode[model.Nodes.Count];
        for (int n = 0; n < nodes.Length; n++)
        {
            ModelNode node = model.Nodes[n];
            int? mesh = null;
            if (node.Mesh is int index && (uint)index < (uint)model.Meshes.Count)
            {
                mesh = meshes.Count;
                ModelMesh source = model.Meshes[index];
                meshes.Add(
                    new ModelMesh
                    {
                        Weights = source.Weights,
                        TargetNames = source.TargetNames,
                        Primitives =
                        [
                            .. source.Primitives.Select(primitive => new MeshPrimitive
                            {
                                Positions = primitive.Positions,
                                Normals = primitive.Normals,
                                Influences = primitive.Influences,
                                Indices = primitive.Indices,
                                Targets = primitive.Targets,
                                Material = materialOf(n),
                            }),
                        ],
                    }
                );
            }

            nodes[n] = new ModelNode
            {
                Name = node.Name,
                Parent = node.Parent,
                Children = node.Children,
                LocalTransform = node.LocalTransform,
                Rest = node.Rest,
                Skin = node.Skin,
                Mesh = mesh,
            };
        }

        return new Model
        {
            Nodes = nodes,
            SceneRoots = model.SceneRoots,
            Meshes = meshes,
            Materials = materials,
            Skins = model.Skins,
            Animations = model.Animations,
        };
    }
}

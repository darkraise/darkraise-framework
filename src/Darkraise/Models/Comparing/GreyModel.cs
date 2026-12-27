using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models.Rendering;
using AlphaMode = Darkraise.Models.AlphaMode;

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
            (_, _) => 0,
            []
        );

    /// <summary>
    /// Every drawn node in a colour of its own, which <see cref="PartAt"/> turns back into the node's place in
    /// <paramref name="parts"/>, counted from 1. What a material cuts out of its surface is cut out here too, or a card of
    /// lashes would stand for all that is seen through it.
    /// </summary>
    public static Model Numbered(Model model, out IReadOnlyList<int> parts, CancellationToken cancellationToken = default)
    {
        int[] nodes = [.. ModelScene.Instances(model, cancellationToken).Select(instance => instance.Node)];
        var place = new int[model.Nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
            place[nodes[i]] = i;
        parts = nodes;
        List<ModelMaterial> materials =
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
        ];
        var cutOut = new Dictionary<(int Node, int Material), int>();
        var images = new SortedSet<int>();
        return Copy(model, materials, MaterialOf, images, cancellationToken);

        int MaterialOf(int node, MeshPrimitive primitive)
        {
            if (MaskOf(model, primitive) is not ModelMaterial mask)
                return place[node];
            (int, int) key = (node, primitive.Material!.Value);
            if (!cutOut.TryGetValue(key, out int material))
            {
                material = cutOut[key] = materials.Count;
                ModelMaterial number = materials[place[node]];
                materials.Add(
                    number with
                    {
                        BaseColorFactor = number.BaseColorFactor with { W = mask.BaseColorFactor.W },
                        BaseColorTexture = mask.BaseColorTexture,
                        AlphaMode = AlphaMode.Mask,
                        AlphaCutoff = mask.AlphaCutoff,
                    }
                );
                if (
                    mask.BaseColorTexture is TextureSlot slot
                    && (uint)slot.Texture < (uint)model.Textures.Count
                    && model.Textures[slot.Texture].Image is int image
                    && (uint)image < (uint)model.Images.Count
                )
                    images.Add(image);
            }

            return material;
        }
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

    /// <summary>A primitive's material when it cuts something out of the surface, else null.</summary>
    public static ModelMaterial? MaskOf(Model model, MeshPrimitive primitive) =>
        primitive.Material is int index
        && (uint)index < (uint)model.Materials.Count
        && model.Materials[index] is { AlphaMode: AlphaMode.Mask } material
            ? material
            : null;

    /// <summary>
    /// Whether a primitive's material can cut holes into it: with a picture or with the alpha of its points. A material that
    /// has neither shows all of the surface or nothing of it.
    /// </summary>
    public static bool HasHoles(Model model, MeshPrimitive primitive) =>
        MaskOf(model, primitive) is ModelMaterial mask
        && (mask.BaseColorTexture is not null || !primitive.Colors.IsEmpty || mask.BaseColorFactor.W < mask.AlphaCutoff);

    /// <summary>The picture in white with its own alpha, or no picture when it cannot be read: then it is drawn without.</summary>
    private static ModelImage Whitened(ModelImage image, CancellationToken cancellationToken)
    {
        var renderer = new SoftwareRenderer();
        try
        {
            using PixelBuffer pixels = renderer.Codecs.DecodeToBuffer(
                ByteSource.FromMemory(image.Data),
                limits: renderer.TextureLimits,
                target: PixelFormat.Rgba8,
                cancellationToken: cancellationToken
            );
            for (int y = 0; y < pixels.Height; y++)
            {
                Span<byte> row = pixels.GetRow(0, y)[..(pixels.Width * 4)];
                for (int x = 0; x < row.Length; x += 4)
                    row.Slice(x, 3).Fill(255);
            }

            using var png = new MemoryStream();
            renderer.Codecs.Encode("png", [new EncodeFrame(pixels)], png, new EncoderOptions(), cancellationToken);
            return new ModelImage { MimeType = "image/png", Data = png.ToArray() };
        }
        catch (Exception error) when (error is ImagingException or InvalidDataException or EndOfStreamException)
        {
            return new ModelImage();
        }
    }

    /// <summary>A copy with other materials; of the pictures only <paramref name="images"/> stay, in white.</summary>
    private static Model Copy(
        Model model,
        List<ModelMaterial> materials,
        Func<int, MeshPrimitive, int> materialOf,
        SortedSet<int> images,
        CancellationToken cancellationToken = default
    )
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
                            .. source.Primitives.Select(primitive =>
                            {
                                int material = materialOf(n, primitive);
                                bool isCutOut = materials[material].AlphaMode == AlphaMode.Mask;
                                return new MeshPrimitive
                                {
                                    Positions = primitive.Positions,
                                    Normals = primitive.Normals,
                                    TexCoords = isCutOut ? primitive.TexCoords : [],
                                    Colors = isCutOut ? WhiteOf(primitive.Colors) : default,
                                    Influences = primitive.Influences,
                                    Indices = primitive.Indices,
                                    Targets = primitive.Targets,
                                    Material = material,
                                };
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
            Textures = images.Count == 0 ? [] : model.Textures,
            Images =
            [
                .. Enumerable
                    .Range(0, images.Count == 0 ? 0 : model.Images.Count)
                    .Select(i => images.Contains(i) ? Whitened(model.Images[i], cancellationToken) : new ModelImage()),
            ],
            Skins = model.Skins,
            Animations = model.Animations,
        };

        static ReadOnlyMemory<Vector4> WhiteOf(ReadOnlyMemory<Vector4> colours) =>
            colours.ToArray().Select(colour => new Vector4(1, 1, 1, colour.W)).ToArray();
    }
}

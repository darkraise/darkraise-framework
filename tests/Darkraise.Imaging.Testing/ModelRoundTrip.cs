using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// A model written as GLB and read back, compared with the source. The tolerance is zero: every float, index, name and
/// PNG or JPEG image matches bit for bit, a converted image matches pixel for pixel, a node with a rest transform reads
/// back with that transform's matrix, a normal scale or occlusion strength without its texture, and an alpha cutoff outside
/// mask mode, are not compared (glTF keeps them only where they apply), and skin weights match within <see cref="WeightTolerance"/>, because the reader
/// divides each vertex's weights by their sum. External images read back embedded, so <see cref="ModelImage.Uri"/> is not
/// compared.
/// </summary>
public static class ModelRoundTrip
{
    /// <summary>How far a read-back joint weight may differ from the source's.</summary>
    public const float WeightTolerance = 1e-6f;

    /// <summary>Writes <paramref name="source"/> as GLB and reads it back.</summary>
    public static (Model ReadBack, GlbWriteResult Result, byte[] Glb) Run(Model source)
    {
        using var output = new MemoryStream();
        GlbWriteResult result = GlbWriter.Write(source, output);
        byte[] glb = output.ToArray();
        using IByteSource bytes = ByteSource.FromMemory(glb);
        return (new GltfReader().Read(bytes, ModelReadOptions.Default), result, glb);
    }

    /// <summary>
    /// <paramref name="source"/> without what glTF cannot hold and the writer leaves out: primitives without a triangle,
    /// meshes left with none, animation channels of nodes given as a matrix and clips left with no channel.
    /// </summary>
    public static Model Expected(Model source)
    {
        var meshMap = new int?[source.Meshes.Count];
        var meshes = new List<ModelMesh>();
        for (int m = 0; m < source.Meshes.Count; m++)
        {
            ModelMesh mesh = source.Meshes[m];
            List<MeshPrimitive> kept = [.. mesh.Primitives.Where(p => p.Positions.Length > 0 && p.Indices.Length >= 3)];
            if (kept.Count == 0)
                continue;
            meshMap[m] = meshes.Count;
            meshes.Add(new ModelMesh { Name = mesh.Name, Primitives = kept });
        }

        List<ModelAnimation> clips = [];
        foreach (ModelAnimation clip in source.Animations)
        {
            List<AnimationChannel> channels = [.. clip.Channels.Where(c => source.Nodes[c.Node].Rest is not null)];
            if (channels.Count > 0)
                clips.Add(new ModelAnimation { Name = clip.Name, Channels = channels });
        }

        return new Model
        {
            Nodes =
            [
                .. source.Nodes.Select(node => new ModelNode
                {
                    Name = node.Name,
                    Parent = node.Parent,
                    Children = node.Children,
                    LocalTransform = node.LocalTransform,
                    Mesh = node.Mesh is int mesh ? meshMap[mesh] : null,
                    Rest = node.Rest,
                    Skin = node.Skin,
                }),
            ],
            SceneRoots = source.SceneRoots,
            Meshes = meshes,
            Materials = source.Materials,
            Textures = source.Textures,
            Images = source.Images,
            Skins = source.Skins,
            Animations = clips,
            Report = source.Report,
        };
    }

    /// <summary>Every way <paramref name="readBack"/> differs from <paramref name="source"/>, which lost nothing on the way.</summary>
    public static List<string> Differences(Model source, Model readBack)
    {
        var differences = new List<string>();
        void Expect(bool same, string what)
        {
            if (!same)
                differences.Add(what);
        }

        Expect(source.Nodes.Count == readBack.Nodes.Count, $"nodes: {source.Nodes.Count} became {readBack.Nodes.Count}");
        for (int n = 0; n < Math.Min(source.Nodes.Count, readBack.Nodes.Count); n++)
        {
            ModelNode a = source.Nodes[n];
            ModelNode b = readBack.Nodes[n];
            string at = $"node {n} ({a.Name})";
            Expect(a.Name == b.Name, $"{at}: name {b.Name}");
            Expect(a.Parent == b.Parent, $"{at}: parent {a.Parent} became {b.Parent}");
            Expect(a.Children.SequenceEqual(b.Children), $"{at}: children");
            Expect(a.Mesh == b.Mesh, $"{at}: mesh {a.Mesh} became {b.Mesh}");
            Expect(a.Skin == b.Skin, $"{at}: skin {a.Skin} became {b.Skin}");
            Expect(Same(a.Rest, b.Rest), $"{at}: rest {a.Rest} became {b.Rest}");
            Matrix4x4 local = a.Rest?.ToMatrix() ?? a.LocalTransform;
            Expect(Same(local, b.LocalTransform), $"{at}: local transform {local} became {b.LocalTransform}");
        }

        Expect(Roots(source).SequenceEqual(Roots(readBack)), "scene roots");

        Expect(source.Meshes.Count == readBack.Meshes.Count, $"meshes: {source.Meshes.Count} became {readBack.Meshes.Count}");
        for (int m = 0; m < Math.Min(source.Meshes.Count, readBack.Meshes.Count); m++)
        {
            ModelMesh a = source.Meshes[m];
            ModelMesh b = readBack.Meshes[m];
            Expect(a.Name == b.Name, $"mesh {m}: name {b.Name}");
            Expect(
                a.Primitives.Count == b.Primitives.Count,
                $"mesh {m}: primitives {a.Primitives.Count} became {b.Primitives.Count}"
            );
            for (int p = 0; p < Math.Min(a.Primitives.Count, b.Primitives.Count); p++)
                Primitive(a.Primitives[p], b.Primitives[p], $"mesh {m} primitive {p}", Expect);
        }

        Expect(
            source.Materials.Count == readBack.Materials.Count,
            $"materials: {source.Materials.Count} became {readBack.Materials.Count}"
        );
        for (int m = 0; m < Math.Min(source.Materials.Count, readBack.Materials.Count); m++)
            Expect(
                Meaningful(source.Materials[m]) == Meaningful(readBack.Materials[m]),
                $"material {m}: {source.Materials[m]} became {readBack.Materials[m]}"
            );
        Expect(source.Textures.SequenceEqual(readBack.Textures), "textures");

        Expect(source.Images.Count == readBack.Images.Count, $"images: {source.Images.Count} became {readBack.Images.Count}");
        for (int i = 0; i < Math.Min(source.Images.Count, readBack.Images.Count); i++)
        {
            ModelImage a = source.Images[i];
            ModelImage b = readBack.Images[i];
            Expect(a.Name == b.Name, $"image {i}: name {b.Name}");
            if (a.MimeType is "image/png" or "image/jpeg")
                Expect(a.Data.Span.SequenceEqual(b.Data.Span), $"image {i}: bytes");
            else
                Expect(SamePixels(a.Data, b.Data), $"image {i}: pixels");
        }

        Expect(source.Skins.Count == readBack.Skins.Count, $"skins: {source.Skins.Count} became {readBack.Skins.Count}");
        for (int s = 0; s < Math.Min(source.Skins.Count, readBack.Skins.Count); s++)
        {
            ModelSkin a = source.Skins[s];
            ModelSkin b = readBack.Skins[s];
            Expect(a.Name == b.Name, $"skin {s}: name {b.Name}");
            Expect(a.Joints.SequenceEqual(b.Joints), $"skin {s}: joints");
            Expect(a.Skeleton == b.Skeleton, $"skin {s}: skeleton");
            Expect(
                a.InverseBindMatrices.Count == b.InverseBindMatrices.Count
                    && a.InverseBindMatrices.Zip(b.InverseBindMatrices).All(pair => Same(pair.First, pair.Second)),
                $"skin {s}: inverse bind matrices"
            );
        }

        Expect(
            source.Animations.Count == readBack.Animations.Count,
            $"clips: {source.Animations.Count} became {readBack.Animations.Count}"
        );
        for (int c = 0; c < Math.Min(source.Animations.Count, readBack.Animations.Count); c++)
        {
            ModelAnimation a = source.Animations[c];
            ModelAnimation b = readBack.Animations[c];
            Expect(a.Name == b.Name, $"clip {c}: name {b.Name}");
            Expect(a.Channels.Count == b.Channels.Count, $"clip {c}: channels {a.Channels.Count} became {b.Channels.Count}");
            for (int k = 0; k < Math.Min(a.Channels.Count, b.Channels.Count); k++)
            {
                AnimationChannel x = a.Channels[k];
                AnimationChannel y = b.Channels[k];
                Expect(
                    x.Node == y.Node
                        && x.Path == y.Path
                        && x.Interpolation == y.Interpolation
                        && Bits(x.Times.Span, y.Times.Span)
                        && Bits(x.Values.Span, y.Values.Span),
                    $"clip {c} channel {k}"
                );
            }
        }

        return differences;
    }

    private static void Primitive(MeshPrimitive a, MeshPrimitive b, string at, Action<bool, string> expect)
    {
        expect(Bits(a.Positions.Span, b.Positions.Span), $"{at}: positions");
        expect(Bits(a.Normals.Span, b.Normals.Span), $"{at}: normals");
        expect(Bits(a.Tangents.Span, b.Tangents.Span), $"{at}: tangents");
        expect(
            a.TexCoords.Count == b.TexCoords.Count
                && a.TexCoords.Zip(b.TexCoords).All(pair => Bits(pair.First.Span, pair.Second.Span)),
            $"{at}: texture coordinates"
        );
        expect(Bits(a.Colors.Span, b.Colors.Span), $"{at}: colours");
        expect(a.Indices.Span.SequenceEqual(b.Indices.Span), $"{at}: indices");
        expect(a.Material == b.Material, $"{at}: material {a.Material} became {b.Material}");
        expect(
            a.Influences.Length == b.Influences.Length,
            $"{at}: influences {a.Influences.Length} became {b.Influences.Length}"
        );
        for (int v = 0; v < Math.Min(a.Influences.Length, b.Influences.Length); v++)
        {
            if (!SameInfluences(a.Influences.Span[v], b.Influences.Span[v]))
            {
                expect(false, $"{at}: vertex {v}'s influences {a.Influences.Span[v]} became {b.Influences.Span[v]}");
                break;
            }
        }
    }

    // The reader keeps a vertex's weighted joints in order, drops the unweighted ones and divides by the sum.
    private static bool SameInfluences(JointInfluences a, JointInfluences b)
    {
        static List<(ushort Joint, float Weight)> Weighted(JointInfluences at)
        {
            var list = new List<(ushort, float)>();
            if (at.Weights.X > 0)
                list.Add((at.Joint0, at.Weights.X));
            if (at.Weights.Y > 0)
                list.Add((at.Joint1, at.Weights.Y));
            if (at.Weights.Z > 0)
                list.Add((at.Joint2, at.Weights.Z));
            if (at.Weights.W > 0)
                list.Add((at.Joint3, at.Weights.W));
            return list;
        }

        List<(ushort Joint, float Weight)> x = Weighted(a);
        List<(ushort Joint, float Weight)> y = Weighted(b);
        float sum = x.Sum(item => item.Weight);
        return x.Count == y.Count
            && x.Zip(y)
                .All(pair =>
                    pair.First.Joint == pair.Second.Joint
                    && MathF.Abs((pair.First.Weight / sum) - pair.Second.Weight) <= WeightTolerance
                );
    }

    private static ModelMaterial Meaningful(ModelMaterial material) =>
        material with
        {
            NormalScale = material.NormalTexture is null ? 1 : material.NormalScale,
            OcclusionStrength = material.OcclusionTexture is null ? 1 : material.OcclusionStrength,
            AlphaCutoff = material.AlphaMode == Darkraise.Models.AlphaMode.Mask ? material.AlphaCutoff : 0.5f,
        };

    private static IEnumerable<int> Roots(Model model) =>
        model.SceneRoots.Count > 0
            ? model.SceneRoots
            : Enumerable.Range(0, model.Nodes.Count).Where(n => model.Nodes[n].Parent < 0);

    private static bool Same(NodeTransform? a, NodeTransform? b) =>
        a is null
            ? b is null
            : b is { } y
                && Bits<float>(
                    [
                        a.Value.Translation.X,
                        a.Value.Translation.Y,
                        a.Value.Translation.Z,
                        a.Value.Rotation.X,
                        a.Value.Rotation.Y,
                        a.Value.Rotation.Z,
                        a.Value.Rotation.W,
                        a.Value.Scale.X,
                        a.Value.Scale.Y,
                        a.Value.Scale.Z,
                    ],
                    [
                        y.Translation.X,
                        y.Translation.Y,
                        y.Translation.Z,
                        y.Rotation.X,
                        y.Rotation.Y,
                        y.Rotation.Z,
                        y.Rotation.W,
                        y.Scale.X,
                        y.Scale.Y,
                        y.Scale.Z,
                    ]
                );

    private static bool Same(Matrix4x4 a, Matrix4x4 b) => Bits<Matrix4x4>([a], [b]);

    private static bool Bits<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
        where T : unmanaged =>
        System
            .Runtime.InteropServices.MemoryMarshal.AsBytes(a)
            .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b));

    private static bool SamePixels(ReadOnlyMemory<byte> a, ReadOnlyMemory<byte> b)
    {
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        using IByteSource x = ByteSource.FromMemory(a);
        using IByteSource y = ByteSource.FromMemory(b);
        using Darkraise.Imaging.Pixels.PixelBuffer first = codecs.DecodeToBuffer(x, target: PixelFormat.Rgba16);
        using Darkraise.Imaging.Pixels.PixelBuffer second = codecs.DecodeToBuffer(y, target: PixelFormat.Rgba16);
        return first.Width == second.Width
            && first.Height == second.Height
            && first.GetPlane(0).Span.SequenceEqual(second.GetPlane(0).Span);
    }
}

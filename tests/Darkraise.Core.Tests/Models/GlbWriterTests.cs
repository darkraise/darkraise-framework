using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;

namespace Darkraise.Tests.Models;

public sealed class GlbWriterTests
{
    private static readonly uint[] Triangle = [0, 1, 2];

    private static MeshPrimitive Primitive(Vector3[] positions, uint[]? indices = null, int? material = null) =>
        new()
        {
            Positions = positions,
            Indices = indices ?? Triangle,
            Material = material,
        };

    private static Model OneMesh(
        MeshPrimitive primitive,
        ModelNode? node = null,
        IReadOnlyList<ModelMaterial>? materials = null
    ) =>
        new()
        {
            Nodes = [node ?? new ModelNode { Mesh = 0, Rest = NodeTransform.Identity }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = [primitive] }],
            Materials = materials ?? [],
        };

    private static Vector3[] Corners => [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];

    private static (byte[] Glb, GlbWriteResult Result) Write(Model model, GlbWriteOptions? options = null)
    {
        using var output = new MemoryStream();
        GlbWriteResult result = GlbWriter.Write(model, output, options);
        return (output.ToArray(), result);
    }

    private static Model Read(byte[] glb)
    {
        using IByteSource source = ByteSource.FromMemory(glb);
        return new GltfReader().Read(source, ModelReadOptions.Default);
    }

    private static JsonDocument Json(byte[] glb)
    {
        int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        return JsonDocument.Parse(glb.AsMemory(20, length));
    }

    private static bool Bits(ReadOnlySpan<Vector3> a, ReadOnlySpan<Vector3> b) =>
        System
            .Runtime.InteropServices.MemoryMarshal.AsBytes(a)
            .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b));

    // A 2 x 1 BMP, 24 bits a pixel, bottom-up: a red pixel and a blue one.
    private static byte[] Bmp()
    {
        byte[] file = new byte[54 + 8];
        "BM"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), 2);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), 8);
        byte[] pixels = [0, 0, 255, 255, 0, 0, 0, 0];
        pixels.CopyTo(file, 54);
        return file;
    }

    private static Model Textured(ModelImage image, int? textureImage = 0) =>
        OneMesh(Primitive(Corners, material: 0), materials: [new ModelMaterial { BaseColorTexture = new TextureSlot(0, 0) }])
            is var model
            ? new Model
            {
                Nodes = model.Nodes,
                SceneRoots = model.SceneRoots,
                Meshes = model.Meshes,
                Materials = model.Materials,
                Textures = [new ModelTexture(textureImage, TextureSampler.Default)],
                Images = [image],
            }
            : null!;

    [Fact]
    public void Write_PositionsAndTransforms_ReadBackBitForBit()
    {
        Vector3[] positions = [new(0.1f, -0f, float.Epsilon), new(1e30f, -1e-30f, 1f / 3), new(float.MaxValue, 0.7f, -2.5f)];
        var rest = new NodeTransform(
            new Vector3(0.1f, -0f, 3e-8f),
            Quaternion.Normalize(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f)),
            new Vector3(1f / 3, 2, 7)
        );
        Model model = OneMesh(
            Primitive(positions),
            new ModelNode
            {
                Mesh = 0,
                Rest = rest,
                LocalTransform = rest.ToMatrix(),
            }
        );

        Model back = Read(Write(model).Glb);

        Assert.True(Bits(positions, back.Meshes[0].Primitives[0].Positions.Span));
        Assert.Equal(rest, back.Nodes[0].Rest);
        Assert.Equal(
            BitConverter.SingleToInt32Bits(-0f),
            BitConverter.SingleToInt32Bits(back.Nodes[0].Rest!.Value.Translation.Y)
        );
        Assert.Equal(rest.ToMatrix(), back.Nodes[0].LocalTransform);
    }

    [Fact]
    public void Write_ANodeGivenAsAMatrix_IsWrittenAsAMatrix_AndAShearedOneIsReported()
    {
        Matrix4x4 sheared = Matrix4x4.Identity with { M21 = 0.5f, M41 = 2 };
        Model model = OneMesh(Primitive(Corners), new ModelNode { Mesh = 0, LocalTransform = sheared });

        (byte[] glb, GlbWriteResult result) = Write(model);

        using JsonDocument json = Json(glb);
        Assert.True(json.RootElement.GetProperty("nodes")[0].TryGetProperty("matrix", out _));
        Model back = Read(glb);
        Assert.Null(back.Nodes[0].Rest);
        Assert.Equal(sheared, back.Nodes[0].LocalTransform);
        Assert.Contains(result.Notes, note => note.Kind == GlbWriteNoteKind.NonTrsMatrix);
    }

    [Fact]
    public void Write_Indices_Are16BitUpTo65535Vertices_And32BitPastIt()
    {
        static int IndexType(int vertices)
        {
            var positions = new Vector3[vertices];
            for (int i = 0; i < vertices; i++)
                positions[i] = new Vector3(i, 0, 0);
            (byte[] glb, _) = Write(OneMesh(Primitive(positions, [0, 1, (uint)(vertices - 1)])));
            Assert.Equal([0u, 1u, (uint)(vertices - 1)], Read(glb).Meshes[0].Primitives[0].Indices.ToArray());
            using JsonDocument json = Json(glb);
            int accessor = json
                .RootElement.GetProperty("meshes")[0]
                .GetProperty("primitives")[0]
                .GetProperty("indices")
                .GetInt32();
            return json.RootElement.GetProperty("accessors")[accessor].GetProperty("componentType").GetInt32();
        }

        Assert.Equal(5123, IndexType(65_535));
        Assert.Equal(5125, IndexType(65_536));
    }

    [Fact]
    public void Write_TheContainer_IsAlignedAndItsLengthsAddUp_WithBoundsWhereGltfNeedsThem()
    {
        var times = new float[] { 0, 0.5f, 1 };
        Model model = OneMesh(Primitive([new(-1, 2, 3), new(4, -5, 6), new(0, 0, -7)])) is var m
            ? new Model
            {
                Nodes = m.Nodes,
                SceneRoots = m.SceneRoots,
                Meshes = m.Meshes,
                Animations =
                [
                    new ModelAnimation
                    {
                        Channels =
                        [
                            new AnimationChannel
                            {
                                Node = 0,
                                Path = AnimationPath.Translation,
                                Times = times,
                                Values = new float[9],
                            },
                            new AnimationChannel
                            {
                                Node = 0,
                                Path = AnimationPath.Scale,
                                Times = times,
                                Values = new float[9],
                            },
                        ],
                    },
                ],
            }
            : null!;

        (byte[] glb, _) = Write(model);

        Assert.Equal(0x46546C67u, BinaryPrimitives.ReadUInt32LittleEndian(glb));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(4)));
        Assert.Equal((uint)glb.Length, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(8)));
        uint jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        Assert.Equal(0u, jsonLength % 4);
        int binary = 20 + (int)jsonLength;
        uint binaryLength = BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binary));
        Assert.Equal(0x004E4942u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binary + 4)));
        Assert.Equal(0u, binaryLength % 4);
        Assert.Equal(glb.Length, binary + 8 + (int)binaryLength);

        using JsonDocument json = Json(glb);
        JsonElement accessors = json.RootElement.GetProperty("accessors");
        JsonElement position = accessors[
            json.RootElement.GetProperty("meshes")[0]
                .GetProperty("primitives")[0]
                .GetProperty("attributes")
                .GetProperty("POSITION")
                .GetInt32()
        ];
        Assert.Equal([-1f, -5f, -7f], position.GetProperty("min").EnumerateArray().Select(v => v.GetSingle()));
        Assert.Equal([4f, 2f, 6f], position.GetProperty("max").EnumerateArray().Select(v => v.GetSingle()));
        JsonElement samplers = json.RootElement.GetProperty("animations")[0].GetProperty("samplers");
        Assert.Equal(samplers[0].GetProperty("input").GetInt32(), samplers[1].GetProperty("input").GetInt32());
        JsonElement input = accessors[samplers[0].GetProperty("input").GetInt32()];
        Assert.Equal(1f, input.GetProperty("max")[0].GetSingle());
        foreach (JsonElement view in json.RootElement.GetProperty("bufferViews").EnumerateArray())
            Assert.Equal(0, view.GetProperty("byteOffset").GetInt64() % 4);
    }

    [Fact]
    public void Write_AnEmissiveColourAboveOne_RoundTripsThroughTheStrengthExtension()
    {
        var emissive = new Vector3(3.3f, 0.7f, 0);
        Model model = OneMesh(Primitive(Corners, material: 0), materials: [new ModelMaterial { EmissiveFactor = emissive }]);

        (byte[] glb, _) = Write(model);

        using JsonDocument json = Json(glb);
        Assert.Equal("KHR_materials_emissive_strength", json.RootElement.GetProperty("extensionsUsed")[0].GetString());
        Assert.True(
            json.RootElement.GetProperty("materials")[0]
                .GetProperty("emissiveFactor")
                .EnumerateArray()
                .All(v => v.GetSingle() <= 1)
        );
        Model back = Read(glb);
        Assert.Equal(emissive, back.Materials[0].EmissiveFactor);
        Assert.Empty(back.Report.Notes);
    }

    [Fact]
    public void Write_AnImageNeitherPngNorJpeg_IsWrittenAsPng_WithItsPixels()
    {
        Model model = Textured(
            new ModelImage
            {
                Name = "picture",
                MimeType = "image/bmp",
                Data = Bmp(),
            }
        );

        (byte[] glb, GlbWriteResult result) = Write(model);

        Assert.Equal(GlbWriteNoteKind.ConvertedImage, Assert.Single(result.Notes).Kind);
        Model back = Read(glb);
        Assert.Equal("image/png", back.Images[0].MimeType);
        Assert.Equal("picture", back.Images[0].Name);
        Assert.Equal(new TextureSlot(0, 0), back.Materials[0].BaseColorTexture);
        using PixelBuffer pixels = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(ByteSource.FromMemory(back.Images[0].Data), target: PixelFormat.Rgba8);
        Assert.Equal((2, 1), (pixels.Width, pixels.Height));
        Assert.Equal([255, 0, 0, 255, 0, 0, 255, 255], pixels.GetPlane(0).Span[..8].ToArray());
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("undecodable")]
    [InlineData("no image")]
    public void Write_ATextureWithoutAUsableImage_LeavesItsSlotsOut(string kind)
    {
        Model model = kind switch
        {
            "empty" => Textured(new ModelImage { Uri = "missing.png" }),
            "undecodable" => Textured(new ModelImage { Data = new byte[] { 1, 2, 3, 4, 5 } }),
            _ => Textured(new ModelImage { Data = Bmp() }, textureImage: null),
        };

        (byte[] glb, GlbWriteResult result) = Write(model);

        Model back = Read(glb);
        Assert.Null(back.Materials[0].BaseColorTexture);
        Assert.Empty(back.Textures);
        Assert.Contains(result.Notes, note => note.Kind is GlbWriteNoteKind.LeftOutImage or GlbWriteNoteKind.LeftOutTexture);
    }

    [Fact]
    public void Write_ASkinAndACubicClip_ReadBack()
    {
        Matrix4x4 bind = Matrix4x4.CreateTranslation(0, -1.25f, 0.1f);
        float[] times = [0, 0.25f, 1];
        float[] values = [.. Enumerable.Range(0, 36).Select(i => i * 0.1f)];
        var model = new Model
        {
            Nodes =
            [
                new ModelNode
                {
                    Mesh = 0,
                    Skin = 0,
                    Rest = NodeTransform.Identity,
                },
                new ModelNode { Name = "bone", Rest = NodeTransform.Identity },
            ],
            SceneRoots = [0, 1],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = Corners,
                            Indices = Triangle,
                            Influences = new JointInfluences[]
                            {
                                new(0, 0, 0, 0, Vector4.UnitX),
                                new(0, 0, 0, 0, Vector4.UnitX),
                                new(0, 0, 0, 0, Vector4.UnitX),
                            },
                        },
                    ],
                },
            ],
            Skins =
            [
                new ModelSkin
                {
                    Name = "rig",
                    Joints = [1],
                    InverseBindMatrices = [bind],
                    Skeleton = 1,
                },
            ],
            Animations =
            [
                new ModelAnimation
                {
                    Name = "wave",
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 1,
                            Path = AnimationPath.Rotation,
                            Interpolation = AnimationInterpolation.CubicSpline,
                            Times = times,
                            Values = values,
                        },
                    ],
                },
            ],
        };

        Model back = Read(Write(model).Glb);

        ModelSkin skin = Assert.Single(back.Skins);
        Assert.Equal(("rig", 1, bind, (int?)1), (skin.Name, skin.Joints[0], skin.InverseBindMatrices[0], skin.Skeleton));
        AnimationChannel channel = Assert.Single(Assert.Single(back.Animations).Channels);
        Assert.Equal(
            (1, AnimationPath.Rotation, AnimationInterpolation.CubicSpline),
            (channel.Node, channel.Path, channel.Interpolation)
        );
        Assert.Equal(times, channel.Times.ToArray());
        Assert.Equal(values, channel.Values.ToArray());
        Assert.Equal(model.Meshes[0].Primitives[0].Influences.ToArray(), back.Meshes[0].Primitives[0].Influences.ToArray());
    }

    [Fact]
    public void Write_AReferenceOutOfRange_IsRefused()
    {
        Model model = OneMesh(Primitive(Corners, [0, 1, 3]));

        var exception = Assert.Throws<ArgumentException>(() => Write(model));
        Assert.Contains("index 3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_AValueJsonCannotHold_IsRefused()
    {
        Model model = OneMesh(Primitive(Corners, material: 0), materials: [new ModelMaterial { MetallicFactor = float.NaN }]);

        Assert.Throws<ArgumentException>(() => Write(model));
    }

    [Fact]
    public void Write_Cancelled_Throws()
    {
        using var output = new MemoryStream();

        Assert.Throws<OperationCanceledException>(() =>
            GlbWriter.Write(OneMesh(Primitive(Corners)), output, cancellationToken: new CancellationToken(canceled: true))
        );
    }
}

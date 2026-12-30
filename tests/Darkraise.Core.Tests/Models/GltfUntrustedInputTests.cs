using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class GltfUntrustedInputTests
{
    private static readonly byte[] Positions = Floats(0, 0, 0, 1, 0, 0, 0, 1, 0);

    public static TheoryData<string, byte[]> MalformedFiles { get; } =
        new()
        {
            { "empty", [] },
            { "not json", "not a model"u8.ToArray() },
            { "root is an array", Json("[]") },
            { "no asset", Json("{}") },
            { "key that is half a letter", Json("""{ "\ud800": 1, "asset": { "version": "2.0" } }""") },
            {
                "key in extras that is half a letter",
                Model(
                    Buffer(),
                    View(),
                    Accessor(),
                    """{ "attributes": { "POSITION": 0 }, "targets": [ { "POSITION": 0 } ] } ], "extras": { "targetN\ud800": 1 }, "more": [ """
                )
            },
            {
                "too deep",
                Json("""{ "asset": { "version": "2.0" }, "extras": """ + new string('[', 100) + new string(']', 100) + "}")
            },
            { "glb header cut short", Glb("""{ "asset": { "version": "2.0" } }""")[..10] },
            { "glb version 1", WithUInt(Glb("""{ "asset": { "version": "2.0" } }"""), 4, 1) },
            { "glb longer than the file", WithUInt(Glb("""{ "asset": { "version": "2.0" } }"""), 8, 4096) },
            { "glb chunk past the end", WithUInt(Glb("""{ "asset": { "version": "2.0" } }"""), 12, 4096) },
            { "glb binary chunk first", WithUInt(Glb("""{ "asset": { "version": "2.0" } }"""), 16, 0x004E4942) },
            {
                "glb buffer longer than its chunk",
                Glb(
                    """{ "asset": { "version": "2.0" }, "buffers": [ { "byteLength": 64 } ], "bufferViews": [ { "buffer": 0, "byteLength": 64 } ], "images": [ { "bufferView": 0, "mimeType": "image/png" } ] }""",
                    [1, 2, 3, 4]
                )
            },
            {
                "buffer without uri outside a glb",
                Model("""{ "byteLength": 36 }""", """{ "buffer": 0, "byteLength": 36 }""", Accessor())
            },
            {
                "data uri shorter than its buffer",
                Model(
                    $$"""{ "byteLength": 64, "uri": "{{DataUri(Positions)}}" }""",
                    """{ "buffer": 0, "byteLength": 36 }""",
                    Accessor()
                )
            },
            {
                "data uri not base64",
                Model("""{ "byteLength": 4, "uri": "data:,abcd" }""", """{ "buffer": 0, "byteLength": 4 }""", Accessor())
            },
            {
                "data uri bad base64",
                Model("""{ "byteLength": 4, "uri": "data:;base64,@@@@" }""", """{ "buffer": 0, "byteLength": 4 }""", Accessor())
            },
            { "view past its buffer", Model(Buffer(), """{ "buffer": 0, "byteOffset": 4, "byteLength": 36 }""", Accessor()) },
            { "view of a missing buffer", Model(Buffer(), """{ "buffer": 3, "byteLength": 36 }""", Accessor()) },
            { "stride under 4", Model(Buffer(), """{ "buffer": 0, "byteLength": 36, "byteStride": 2 }""", Accessor()) },
            { "stride under the element", Model(Buffer(), """{ "buffer": 0, "byteLength": 36, "byteStride": 8 }""", Accessor()) },
            { "accessor past its view", Model(Buffer(), View(), Accessor(count: 4)) },
            {
                "accessor offset past its view",
                Model(
                    Buffer(),
                    View(),
                    """{ "bufferView": 0, "byteOffset": 4, "componentType": 5126, "count": 3, "type": "VEC3" }"""
                )
            },
            {
                "accessor of a missing view",
                Model(Buffer(), View(), """{ "bufferView": 9, "componentType": 5126, "count": 3, "type": "VEC3" }""")
            },
            { "accessor count zero", Model(Buffer(), View(), Accessor(count: 0)) },
            { "accessor without type", Model(Buffer(), View(), """{ "bufferView": 0, "componentType": 5126, "count": 3 }""") },
            {
                "unknown component type",
                Model(Buffer(), View(), """{ "bufferView": 0, "componentType": 5127, "count": 3, "type": "VEC3" }""")
            },
            {
                "position not vec3",
                Model(Buffer(), View(), """{ "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC2" }""")
            },
            { "sparse count past the accessor", Model(Buffer([0, 0, 0, 0]), View(36, 4), Sparse(count: 4)) },
            { "sparse index past the accessor", Model(Buffer([7, 0, 0, 0]), View(36, 4), Sparse(count: 1)) },
            {
                "primitive without position",
                Model(Buffer(), View(), Accessor(), primitive: """{ "attributes": { "NORMAL": 0 } }""")
            },
            {
                "attribute count differs",
                Model(
                    Buffer(),
                    View(),
                    Accessor() + "," + Accessor(count: 2),
                    primitive: """{ "attributes": { "POSITION": 0, "NORMAL": 1 } }"""
                )
            },
            {
                "index past the vertices",
                Model(
                    Buffer(UShorts(0, 1, 3, 0)),
                    View(36, 6),
                    Accessor() + """, { "bufferView": 1, "componentType": 5123, "count": 3, "type": "SCALAR" }""",
                    primitive: """{ "attributes": { "POSITION": 0 }, "indices": 1 }"""
                )
            },
            {
                "float indices",
                Model(Buffer(), View(), Accessor(), primitive: """{ "attributes": { "POSITION": 0 }, "indices": 0 }""")
            },
            {
                "unknown mode",
                Model(Buffer(), View(), Accessor(), primitive: """{ "attributes": { "POSITION": 0 }, "mode": 7 }""")
            },
            { "attributes not an object", Model(Buffer(), View(), Accessor(), primitive: """{ "attributes": [] }""") },
            {
                "material index past the list",
                Model(Buffer(), View(), Accessor(), primitive: """{ "attributes": { "POSITION": 0 }, "material": 0 }""")
            },
            { "node mesh past the list", Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "mesh": 0 } ] }""") },
            {
                "node in a cycle",
                Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "children": [ 1 ] }, { "children": [ 0 ] } ] }""")
            },
            { "node its own child", Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "children": [ 0 ] } ] }""") },
            {
                "node with two parents",
                Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "children": [ 2 ] }, { "children": [ 2 ] }, { } ] }""")
            },
            {
                "matrix of 15",
                Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "matrix": [ 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0 ] } ] }""")
            },
            { "name not a string", Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "name": 4 } ] }""") },
            {
                "scene of a child",
                Json(
                    """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [ 1 ] } ], "nodes": [ { "children": [ 1 ] }, { } ] }"""
                )
            },
            { "scene past the list", Json("""{ "asset": { "version": "2.0" }, "scene": 1, "scenes": [ { } ] }""") },
            { "texture of a missing image", Json("""{ "asset": { "version": "2.0" }, "textures": [ { "source": 0 } ] }""") },
            { "image without data", Json("""{ "asset": { "version": "2.0" }, "images": [ { "name": "x" } ] }""") },
            { "unknown alpha mode", Json("""{ "asset": { "version": "2.0" }, "materials": [ { "alphaMode": "GLOW" } ] }""") },
            { "unknown filter", Json("""{ "asset": { "version": "2.0" }, "samplers": [ { "magFilter": 1 } ] }""") },
            {
                "fractional index",
                Json("""{ "asset": { "version": "2.0" }, "nodes": [ { "mesh": 0.5 } ], "meshes": [ { } ] }""")
            },
            { "required extension not a string", Json("""{ "asset": { "version": "2.0" }, "extensionsRequired": [ 1 ] }""") },
        };

    [Theory]
    [MemberData(nameof(MalformedFiles))]
    public void Read_RefusesAMalformedFileWithAFileFormatException(string name, byte[] file)
    {
        _ = name;
        Exception? exception = Record.Exception(() => Read(file));

        Assert.IsAssignableFrom<FileFormatException>(exception);
    }

    public static TheoryData<string, ModelLimits> LimitsPassed { get; } =
        new()
        {
            {
                "input",
                new ModelLimits { MaxInputBytes = 100 }
            },
            {
                "json",
                new ModelLimits { MaxJsonBytes = 100 }
            },
            {
                "nodes",
                new ModelLimits { MaxNodes = 1 }
            },
            {
                "meshes",
                new ModelLimits { MaxMeshes = 1 }
            },
            {
                "primitives",
                new ModelLimits { MaxPrimitives = 2 }
            },
            {
                "vertices",
                new ModelLimits { MaxVertices = 8 }
            },
            {
                "indices",
                new ModelLimits { MaxIndices = 8 }
            },
            {
                "buffers",
                new ModelLimits { MaxBufferBytes = 40 }
            },
            {
                "images",
                new ModelLimits { MaxImages = 1 }
            },
            {
                "image bytes",
                new ModelLimits { MaxImageBytes = 6 }
            },
        };

    [Theory]
    [MemberData(nameof(LimitsPassed))]
    public void Read_RefusesAModelPastALimitBeforeLoadingIt(string name, ModelLimits limits)
    {
        _ = name;
        Assert.Throws<ModelLimitExceededException>(() => Read(LimitsModel(), new ModelReadOptions { Limits = limits }));
    }

    [Fact]
    public void Read_LoadsTheLimitsModelUnderDefaultLimits()
    {
        Model model = Read(LimitsModel());

        Assert.Equal(3, model.Meshes.Sum(mesh => mesh.Primitives.Count));
        Assert.Equal(2, model.Images.Count);
    }

    [Theory]
    [InlineData("""{ "componentType": 5126, "count": 2147483647, "type": "VEC3" }""", """{ "attributes": { "POSITION": 0 } }""")]
    [InlineData(
        """{ "componentType": 5126, "count": 3, "type": "VEC3" }, { "componentType": 5125, "count": 2147483647, "type": "SCALAR" }""",
        """{ "attributes": { "POSITION": 0 }, "indices": 1 }"""
    )]
    public void Read_RefusesAHugeAccessorWithoutAViewBeforeAllocatingIt(string accessors, string primitive)
    {
        byte[] file = Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "meshes": [ { "primitives": [ {{primitive}} ] } ],
              "accessors": [ {{accessors}} ]
            }
            """
        );

        Assert.Throws<ModelLimitExceededException>(() => Read(file));
    }

    // Without a buffer view an accessor stands for zeros, so its count costs the file nothing.
    [Fact]
    public void Read_CountsWhatSkinsAndClipsTake()
    {
        const int Many = 100_000_000;
        byte[] skin = Json(
            $$"""{ "asset": { "version": "2.0" }, "nodes": [{}], "accessors": [{ "componentType": 5126, "type": "MAT4", "count": {{Many}} }], "skins": [{ "joints": [0], "inverseBindMatrices": 0 }] }"""
        );
        long before = GC.GetAllocatedBytesForCurrentThread();
        ModelSkin read = Assert.Single(Read(skin).Skins);
        Assert.Equal(1, read.InverseBindMatrices.Count);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(skin, new ModelReadOptions { Limits = new ModelLimits { MaxBufferBytes = 63 } })
        );

        // One key for each of the two accessors: 4 bytes and 12, however many channels name them, and 128 for the clip itself.
        const string Channel = """{ "sampler": 0, "target": { "node": 0, "path": "translation" } }""";
        byte[] Clip(int count) =>
            Json(
                $$"""{ "asset": { "version": "2.0" }, "nodes": [{}], "accessors": [{ "componentType": 5126, "type": "SCALAR", "count": {{count}} }, { "componentType": 5126, "type": "VEC3", "count": {{count}} }], "animations": [{ "samplers": [{ "input": 0, "output": 1 }], "channels": [{{Channel}}, {{Channel}}] }] }"""
            );
        Model clip = Read(Clip(1), new ModelReadOptions { Limits = new ModelLimits { MaxBufferBytes = 144 } });
        Assert.Equal(2, Assert.Single(clip.Animations).Channels.Count);
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(Clip(1), new ModelReadOptions { Limits = new ModelLimits { MaxBufferBytes = 143 } })
        );
        before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(Clip(Many), new ModelReadOptions { Limits = new ModelLimits { MaxBufferBytes = Many } })
        );
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
    }

    // Walked from every node up to the root this takes half a minute and hears no stop.
    [Fact]
    public void Read_LoadsALongChainOfNodes()
    {
        const int Count = 200_000;
        IEnumerable<string> nodes = Enumerable
            .Range(0, Count)
            .Select(node => node + 1 < Count ? $$"""{"children":[{{node + 1}}]}""" : "{}");

        Model model = Read(Json($$"""{ "asset": { "version": "2.0" }, "nodes": [{{string.Join(',', nodes)}}] }"""));

        Assert.Equal(Count - 2, model.Nodes[^1].Parent);
    }

    [Fact]
    public void Read_KeepsAThousandNotes_AndCutsLongNames()
    {
        string names = string.Join(',', Enumerable.Repeat($"\"{new string('x', 5_000)}\"", 1_200));

        Model model = Read(Json($$"""{ "asset": { "version": "2.0" }, "extensionsUsed": [{{names}}] }"""));

        Assert.Equal(1_001, model.Report.Notes.Count);
        Assert.True(model.Report.Notes[0].Message.Length < 300);
        Assert.Contains("more than 1000 notes", model.Report.Notes[^1].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("materials")]
    [InlineData("textures")]
    public void Read_CountsMaterialsAndTextures(string what)
    {
        byte[] file = Json($$"""{ "asset": { "version": "2.0" }, "{{what}}": [{}, {}] }""");

        Read(file, new ModelReadOptions { Limits = new ModelLimits { MaxMaterials = 2 } });
        Assert.Throws<ModelLimitExceededException>(() =>
            Read(file, new ModelReadOptions { Limits = new ModelLimits { MaxMaterials = 1 } })
        );
    }

    // The accessor has three matrices, the first two of them sparse; the skin has one joint.
    [Fact]
    public void Read_TakesTheSparseMatricesThatASkinNeeds()
    {
        float[] first = [2, .. new float[15]];
        float[] second = [3, .. new float[15]];
        byte[] data = Concat([0, 1, 0, 0], Floats(first), Floats(second));

        Model model = Read(
            Json(
                $$"""
                { "asset": { "version": "2.0" }, "nodes": [{}], "skins": [{ "joints": [0], "inverseBindMatrices": 0 }],
                  "buffers": [{ "byteLength": {{data.Length}}, "uri": "{{DataUri(data)}}" }],
                  "bufferViews": [{ "buffer": 0, "byteLength": 4 }, { "buffer": 0, "byteOffset": 4, "byteLength": 128 }],
                  "accessors": [{ "componentType": 5126, "type": "MAT4", "count": 3, "sparse": { "count": 2,
                    "indices": { "bufferView": 0, "componentType": 5121 }, "values": { "bufferView": 1 } } }] }
                """
            )
        );

        Assert.Equal(2, Assert.Single(Assert.Single(model.Skins).InverseBindMatrices).M11);
    }

    [Fact]
    public void Read_RefusesAHugeGlbBinaryBufferBeforeAllocatingIt()
    {
        byte[] file = Glb(
            """{ "asset": { "version": "2.0" }, "buffers": [ { "byteLength": 64 } ], "bufferViews": [ { "buffer": 0, "byteLength": 64 } ], "images": [ { "bufferView": 0, "mimeType": "image/png" } ] }""",
            new byte[64]
        );

        Assert.Throws<ModelLimitExceededException>(() =>
            Read(file, new ModelReadOptions { Limits = new ModelLimits { MaxBufferBytes = 63 } })
        );
    }

    [Fact]
    public void Read_StopsWhenCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var options = new ModelReadOptions
        {
            ResolveFile = _ =>
            {
                cancellation.Cancel();
                return null;
            },
        };
        byte[] file = Json("""{ "asset": { "version": "2.0" }, "images": [ { "uri": "a.png" }, { "uri": "b.png" } ] }""");

        Assert.Throws<OperationCanceledException>(() => Read(file, options, cancellation.Token));
        Assert.Throws<OperationCanceledException>(() =>
            Read(Json("""{ "asset": { "version": "2.0" } }"""), cancellationToken: new CancellationToken(true))
        );
    }

    // Two meshes would pass MaxMeshes = 1, two nodes MaxNodes = 1, three primitives MaxPrimitives = 2, 9 vertices
    // MaxVertices = 8, 9 indices MaxIndices = 8, two images MaxImages = 1 and 12 image bytes MaxImageBytes = 6.
    private static byte[] LimitsModel()
    {
        byte[] buffer = Concat(Positions, UShorts(0, 1, 2, 0), [1, 2, 3, 4, 5, 6, 7, 8]);
        return Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "scenes": [ { "nodes": [ 0, 1 ] } ],
              "nodes": [ { "mesh": 0 }, { "mesh": 1 } ],
              "meshes": [
                { "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1 }, { "attributes": { "POSITION": 0 }, "indices": 1 } ] },
                { "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1 } ] }
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5123, "count": 3, "type": "SCALAR" }
              ],
              "bufferViews": [ { "buffer": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 6 }, { "buffer": 0, "byteOffset": 44, "byteLength": 6 } ],
              "buffers": [ { "byteLength": {{buffer.Length}}, "uri": "{{DataUri(buffer)}}" } ],
              "images": [ { "bufferView": 2, "mimeType": "image/png" }, { "bufferView": 2, "mimeType": "image/png" } ]
            }
            """
        );
    }

    private static string Buffer(byte[]? extra = null)
    {
        byte[] data = extra is null ? Positions : Concat(Positions, extra);
        return $$"""{ "byteLength": {{data.Length}}, "uri": "{{DataUri(data)}}" }""";
    }

    private static string View(int offset = 0, int length = 36) =>
        offset == 0
            ? $$"""{ "buffer": 0, "byteLength": {{length}} }"""
            : $$"""{ "buffer": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": {{offset}}, "byteLength": {{length}} }""";

    private static string Accessor(int count = 3) =>
        $$"""{ "bufferView": 0, "componentType": 5126, "count": {{count}}, "type": "VEC3" }""";

    // The sparse indices are one byte, at the start of view 1.
    private static string Sparse(int count) =>
        $$"""
            { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3",
              "sparse": { "count": {{count}}, "indices": { "bufferView": 1, "componentType": 5121 }, "values": { "bufferView": 0 } } }
            """;

    private static byte[] Model(
        string buffer,
        string views,
        string accessors,
        string primitive = """{ "attributes": { "POSITION": 0 } }"""
    ) =>
        Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "meshes": [ { "primitives": [ {{primitive}} ] } ],
              "accessors": [ {{accessors}} ],
              "bufferViews": [ {{views}} ],
              "buffers": [ {{buffer}} ]
            }
            """
        );

    private static byte[] WithUInt(byte[] file, int offset, uint value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }
}

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Models;
using static Darkraise.Tests.Models.FbxRecord;
using static Darkraise.Tests.Models.FbxTestFiles;

namespace Darkraise.Tests.Models;

public sealed class FbxUntrustedInputTests
{
    private static byte[] Quad =>
        Scene([Model(1, "Quad"), Mesh(2, "Quad", QuadVertices, [0, 1, 2, ~3])], [(1, 0, null), (2, 1, null)]);

    public static TheoryData<string, byte[]> MalformedFiles { get; } =
        new()
        {
            { "empty", [] },
            { "header cut short", Write([])[..20] },
            { "not fbx", "a model it is not, at least not this one"u8.ToArray() },
            { "record past the end", WithUInt(Quad, 27, 1_000_000) },
            { "record ends before its name", WithUInt(Quad, 27, 30) },
            { "properties longer than the record", WithUInt(Quad, 35, 100_000) },
            { "more properties than bytes", WithUInt(Quad, 31, 100_000) },
            { "cut in the middle", Quad[..(Quad.Length / 2)] },
            { "unknown property type", Write([new FbxRecord("Odd", 1)]).Replace((byte)'I', (byte)'Q', start: 27 + 13 + 3) },
            {
                "array of unknown encoding",
                Write([new FbxRecord("Values", new[] { 1, 2, 3 })]).WithUIntAt(27 + 13 + 6 + 1 + 4, 7)
            },
            {
                "raw array shorter than its length",
                Write([new FbxRecord("Values", new[] { 1, 2, 3 })]).WithUIntAt(27 + 13 + 6 + 1, 4)
            },
            {
                "compressed array shorter than its length",
                Write([new FbxRecord("Values", new[] { 1, 2, 3 })], compress: true).WithUIntAt(27 + 13 + 6 + 1, 400)
            },
            {
                "compressed array not zlib",
                Write([new FbxRecord("Values", new[] { 1, 2, 3 })], compress: true).Replace(0x78, 0x00, start: 27 + 13 + 6 + 13)
            },
            {
                "control point out of range",
                Scene([Model(1, "Quad"), Mesh(2, "Quad", QuadVertices, [0, 1, 2, ~9])], [(1, 0, null), (2, 1, null)])
            },
            {
                "vertices not in threes",
                Scene([Model(1, "Quad"), Mesh(2, "Quad", [0, 0], [0, 1, ~2])], [(1, 0, null), (2, 1, null)])
            },
            {
                "vertices of the wrong type",
                Scene(
                    [Model(1, "Quad"), new FbxRecord("Geometry", 2L, "Quad", "Mesh").With(new FbxRecord("Vertices", "text"))],
                    [(1, 0, null), (2, 1, null)]
                )
            },
        };

    [Theory]
    [MemberData(nameof(MalformedFiles))]
    public void AMalformedFile_IsRefusedWithAFormatError(string name, byte[] file)
    {
        Exception? error = Record.Exception(() => FbxReaderTests.Read(file));

        Assert.True(error is FileFormatException, $"{name}: {error?.GetType().Name ?? "no exception"} {error?.Message}");
    }

    [Fact]
    public void AnAsciiFile_IsRefusedAsUnsupported_ByName()
    {
        var error = Assert.Throws<UnsupportedFormatException>(() =>
            FbxReaderTests.Read("; FBX 7.4.0 project file\nFBXHeaderExtension:  {\n}"u8.ToArray())
        );

        Assert.Contains("ASCII", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AVersionOutsideSeven_IsRefusedAsUnsupported() =>
        Assert.Throws<UnsupportedFormatException>(() => FbxReaderTests.Read(Write([], version: 6100)));

    [Fact]
    public void TooManyRecords_PassTheLimit()
    {
        FbxRecord[] many = [.. Enumerable.Range(0, 50).Select(i => new FbxRecord("R", i))];

        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(Write(many), limits: new ModelLimits { MaxRecords = 40 })
        );
    }

    [Fact]
    public void RecordsNestedTooDeep_PassTheLimit()
    {
        FbxRecord deep = new("Leaf", 1);
        for (int i = 0; i < 100; i++)
            deep = new FbxRecord("Level").With(deep);

        Assert.Throws<ModelLimitExceededException>(() => FbxReaderTests.Read(Write([deep])));
    }

    [Fact]
    public void AnArrayDeclaringMoreThanTheBufferLimit_IsRefusedBeforeItIsInflated()
    {
        // A small compressed array that declares four million elements: the limit is checked against the declared size.
        byte[] file = Write([new FbxRecord("Values", new int[4_000_000])], compress: true);

        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(file, limits: new ModelLimits { MaxBufferBytes = 1_000_000 })
        );
    }

    [Fact]
    public void ParentConnectionsInACycle_EndWithEveryNodeLoaded()
    {
        byte[] file = Scene(
            [Model(1, "A", "Null"), Model(2, "B", "Null"), Model(3, "C", "Null")],
            [(1, 3, null), (2, 1, null), (3, 2, null)]
        );

        Model model = FbxReaderTests.Read(file);

        Assert.Equal(3, model.Nodes.Count);
        Assert.Contains(model.Nodes, node => node.Parent < 0);
        for (int node = 0; node < model.Nodes.Count; node++)
            _ = model.WorldTransform(node);
    }

    [Fact]
    public void ALayerIndexOutsideItsData_GivesTheDefaultValue()
    {
        byte[] file = Scene(
            [
                Model(1, "Quad"),
                Mesh(
                    2,
                    "Quad",
                    QuadVertices,
                    [0, 1, 2, ~3],
                    Layer(
                        "LayerElementUV",
                        "ByPolygonVertex",
                        "IndexToDirect",
                        "UV",
                        new double[] { 0, 0, 1, 0 },
                        "UVIndex",
                        [0, 1, 99, -1]
                    )
                ),
            ],
            [(1, 0, null), (2, 1, null)]
        );

        MeshPrimitive primitive = FbxReaderTests.Read(file).Meshes[0].Primitives[0];

        Assert.Equal(4, primitive.TexCoords[0].Length);
    }

    private static byte[] WithUInt(byte[] file, int offset, uint value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }
}

internal static class FbxBytes
{
    public static byte[] WithUIntAt(this byte[] file, int offset, uint value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    /// <summary>A copy with the first <paramref name="from"/> byte at or after <paramref name="start"/> replaced.</summary>
    public static byte[] Replace(this byte[] file, byte from, byte to, int start)
    {
        byte[] copy = [.. file];
        int at = Array.IndexOf(copy, from, start);
        copy[at] = to;
        return copy;
    }
}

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
    public void SmallProperties_AreChargedForTheObjectsTheyBecome()
    {
        // Two bytes each in the file.
        byte[] file = Write([new FbxRecord("Values", [.. Enumerable.Repeat((object)true, 10_000)])]);

        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(file, limits: new ModelLimits { MaxBufferBytes = 300_000 })
        );
        FbxReaderTests.Read(file, limits: new ModelLimits { MaxBufferBytes = 330_000 });
    }

    [Fact]
    public void ACurveThatMovesManyNodes_IsReadOnce()
    {
        const int Keys = 50_000;
        const int Nodes = 200;
        double[] seconds = [.. Enumerable.Range(0, Keys).Select(key => (double)key)];
        List<(long, long, string?)> links = [(1001, 1000, null), (1002, 1001, null), (1003, 1002, "d|X")];
        links.AddRange(Enumerable.Range(1, Nodes).Select(node => ((long)1002, (long)node, (string?)"Lcl Translation")));
        byte[] file = Scene(
            [
                .. Enumerable.Range(1, Nodes).Select(node => Model(node, "N", "Null")),
                Stack(1000, "Take"),
                AnimationLayer(1001, "Base"),
                CurveNode(1002, "T", 0, 0, 0),
                Curve(1003, seconds, new float[Keys], [0x4], new float[4]),
            ],
            links
        );
        long before = GC.GetAllocatedBytesForCurrentThread();

        // The samples of the first nodes pass the limit; a copy of the curve for each node would be 400 MB before that.
        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(file, limits: new ModelLimits { MaxBufferBytes = 16_000_000 })
        );
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024 * 1024);
    }

    [Fact]
    public void TheSamplesOfALongCubicCurve_TakeNoMoreThanTheyAreChargedFor()
    {
        byte[] file = Scene(
            [
                Model(1, "Mover", "Null"),
                Stack(100, "Take"),
                AnimationLayer(101, "Base"),
                CurveNode(102, "T", 0, 0, 0),
                Curve(103, [0, 100_000], [0, 1], [0x408], new float[4]),
            ],
            [(1, 0, null), (101, 100, null), (102, 101, null), (102, 1, "Lcl Translation"), (103, 102, "d|X")]
        );
        long before = GC.GetAllocatedBytesForCurrentThread();

        // 30 samples a second are 24 MB of times; the 44 bytes of each sample's channels pass the limit.
        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(file, limits: new ModelLimits { MaxBufferBytes = 80_000_000 })
        );
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 32 * 1024 * 1024);
    }

    [Fact]
    public void ALayerLinkedAgain_CountsOnce_AndWhatLayersMoveIsCharged()
    {
        const int Nodes = 100;
        byte[] Take(int links, int layers) =>
            Scene(
                [
                    .. Enumerable.Range(1, Nodes).Select(node => Model(node, "N", "Null")),
                    Stack(1000, "Take"),
                    .. Enumerable.Range(2000, layers).Select(layer => AnimationLayer(layer, "L", Integer("BlendMode", 0))),
                    CurveNode(1002, "T", 0, 0, 0),
                    Curve(1003, [0, 1], [0, 1], [0x4], new float[4]),
                ],
                [
                    .. Enumerable.Range(0, links * layers).Select(link => (2000L + (link % layers), 1000L, (string?)null)),
                    .. Enumerable.Range(2000, layers).Select(layer => (1002L, (long)layer, (string?)null)),
                    (1003, 1002, "d|X"),
                    .. Enumerable.Range(1, Nodes).Select(node => (1002L, (long)node, (string?)"Lcl Translation")),
                ]
            );

        // An additive layer that counted twice would move the node twice as far.
        AnimationChannel once = FbxReaderTests.Read(Take(1, 2)).Animations[0].Channels[0];
        AnimationChannel again = FbxReaderTests.Read(Take(50, 2)).Animations[0].Channels[0];
        Assert.Equal(once.Values.ToArray(), again.Values.ToArray());
        // 64 bytes for each node of each layer: 200 layers are 1.28 MB of them, two are next to nothing.
        var limits = new ModelLimits { MaxBufferBytes = 1_000_000 };
        FbxReaderTests.Read(Take(1, 2), limits: limits);
        Assert.Throws<ModelLimitExceededException>(() => FbxReaderTests.Read(Take(1, 200), limits: limits));
    }

    [Fact]
    public void AClusterLinkedAgain_WeighsOnce()
    {
        double[] still = TranslationMatrix(0, 0, 0);
        byte[] file = Scene(
            [
                Model(1, "Body"),
                Mesh(2, "Body", QuadVertices, [0, 1, 2, ~3]),
                Model(3, "Hip", "LimbNode"),
                new FbxRecord("Deformer", 10L, "Skin\0\u0001Deformer", "Skin"),
                Cluster(11, [0, 1, 2, 3], [1, 1, 1, 1], still, still),
            ],
            [
                (1, 0, null),
                (2, 1, null),
                (3, 0, null),
                (10, 2, null),
                .. Enumerable.Repeat(((long)11, (long)10, (string?)null), 50),
                (3, 11, null),
            ]
        );

        Model model = FbxReaderTests.Read(file);

        Assert.Equal([1], Assert.Single(model.Skins).Joints);
        Assert.Equal(1, model.Meshes[0].Primitives[0].Influences.Span[2].Weights.X);
    }

    [Fact]
    public void AGeometryDrawnWithOtherMaterials_CountsItsPrimitivesAgain()
    {
        byte[] file = Scene(
            [Model(1, "A"), Model(2, "B"), Mesh(3, "Quad", QuadVertices, [0, 1, 2, ~3]), Material(4, "Red")],
            [(1, 0, null), (2, 0, null), (3, 1, null), (3, 2, null), (4, 2, null)]
        );

        Assert.Equal(2, FbxReaderTests.Read(file, limits: new ModelLimits { MaxPrimitives = 2 }).Meshes.Count);
        Assert.Throws<ModelLimitExceededException>(() =>
            FbxReaderTests.Read(file, limits: new ModelLimits { MaxPrimitives = 1 })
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

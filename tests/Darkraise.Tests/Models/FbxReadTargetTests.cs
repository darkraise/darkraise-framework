using System.IO.Compression;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Models;

public sealed class FbxReadTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("fbx-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Models"], target.InstrumentPrefixes);
        Assert.Equal("fbx-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Models/Fbx", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/Wavefront/ObjTriangulator.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelLimits.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/FbxReadTarget.cs", target.SourcePaths);
    }

    [Fact]
    public void Every_seed_passes()
    {
        string seeds = VerificationAssets.Path(Path.Combine("fuzz", "fbx-read", "seeds"));
        Assert.NotEmpty(Directory.GetFiles(seeds));
        foreach (string seed in Directory.GetFiles(seeds))
        {
            FuzzVerdict verdict = Evaluate(File.ReadAllBytes(seed));
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{Path.GetFileName(seed)}: {verdict.Kind} {verdict.Message}");
        }
    }

    [Fact]
    public void A_refused_file_passes()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate("Kaydara FBX Binary  \0\u001A\0"u8.ToArray()).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate("; FBX 7.4.0 project file"u8.ToArray()).Kind);
    }

    // The most vertices a file can make under the target's limits: one triangle per three control points, every corner
    // its own vertex with a normal, four UV sets and a colour, all from compressed arrays of zeros but the polygon list.
    [Fact]
    public void The_peak_input_passes_within_its_heap_ceiling()
    {
        int corners = (int)FbxReadTarget.Limits.MaxVertices / 3 * 3;
        int[] polygons = new int[corners];
        for (int i = 0; i < corners; i++)
            polygons[i] = i % 3 == 2 ? ~i : i;
        var layers = new List<Node>
        {
            Layer("LayerElementNormal", "Normals", corners * 3),
            Layer("LayerElementColor", "Colors", corners * 4),
        };
        for (int set = 0; set < 4; set++)
            layers.Add(Layer("LayerElementUV", "UV", corners * 2, set));
        Node geometry = new Node(
            "Geometry",
            [Long(2), Text("Peak"), Text("Mesh")],
            [new Node("Vertices", [Doubles(corners * 3)], []), new Node("PolygonVertexIndex", [Ints(polygons)], []), .. layers]
        );
        Node model = new Node("Model", [Long(1), Text("Peak"), Text("Mesh")], []);
        byte[] file = FbxFile(
            new Node("Objects", [], [model, geometry]),
            new Node(
                "Connections",
                [],
                [new Node("C", [Text("OO"), Long(1), Long(0)], []), new Node("C", [Text("OO"), Long(2), Long(1)], [])]
            )
        );
        Assert.True(file.Length <= FbxReadTarget.MaxFileBytes, $"the peak input is {file.Length} bytes");

        FuzzVerdict verdict = Evaluate(file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.HeapBytes > corners * 64L, $"the peak input allocated only {verdict.HeapBytes} bytes");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("fbx-read")!, input, FuzzOracle.TheoryDeadline);
    }

    private static Node Layer(string element, string data, int length, int index = 0) =>
        new(
            element,
            [Int(index)],
            [
                new Node("MappingInformationType", [Text("ByPolygonVertex")], []),
                new Node("ReferenceInformationType", [Text("Direct")], []),
                new Node(data, [Doubles(length)], []),
            ]
        );

    private static byte[] FbxFile(params Node[] roots)
    {
        using var stream = new MemoryStream();
        stream.Write("Kaydara FBX Binary  \0\u001A\0"u8);
        stream.Write(BitConverter.GetBytes(7400));
        foreach (Node root in roots)
            root.Write(stream);
        stream.Write(new byte[13 + 16]);
        return stream.ToArray();
    }

    private sealed record Node(string Name, byte[][] Properties, Node[] Children)
    {
        public void Write(Stream stream)
        {
            long start = stream.Position;
            byte[] properties = [.. Properties.SelectMany(p => p)];
            stream.Write(new byte[12]);
            stream.WriteByte((byte)Name.Length);
            stream.Write(Encoding.ASCII.GetBytes(Name));
            stream.Write(properties);
            foreach (Node child in Children)
                child.Write(stream);
            if (Children.Length > 0)
                stream.Write(new byte[13]);
            long end = stream.Position;
            stream.Position = start;
            stream.Write(BitConverter.GetBytes((uint)end));
            stream.Write(BitConverter.GetBytes((uint)Properties.Length));
            stream.Write(BitConverter.GetBytes((uint)properties.Length));
            stream.Position = end;
        }
    }

    private static byte[] Long(long value) => [(byte)'L', .. BitConverter.GetBytes(value)];

    private static byte[] Int(int value) => [(byte)'I', .. BitConverter.GetBytes(value)];

    private static byte[] Text(string value) =>
        [(byte)'S', .. BitConverter.GetBytes(value.Length), .. Encoding.ASCII.GetBytes(value)];

    private static byte[] Doubles(int length) => Array('d', length, new byte[length * 8]);

    private static byte[] Ints(int[] values) => Array('i', values.Length, [.. values.SelectMany(BitConverter.GetBytes)]);

    private static byte[] Array(char type, int length, byte[] raw)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw);
        byte[] stored = output.ToArray();
        return
        [
            (byte)type,
            .. BitConverter.GetBytes(length),
            .. BitConverter.GetBytes(1),
            .. BitConverter.GetBytes(stored.Length),
            .. stored,
        ];
    }
}

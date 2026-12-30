using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonMeshFileTests
{
    [Fact]
    public void AFile_HoldsWhatItSays()
    {
        PolygonMesh mesh = Read(Leaf).Mesh;

        Assert.Equal("leaf", mesh.Name);
        Assert.Equal(new Vector3(0, 1, 0.5f), mesh.Points.Span[3]);
        Assert.Equal([0, 1, 2, 3], mesh.Corners.ToArray());
        Assert.Equal(2, mesh.TriangleCount);
        Assert.Equal(new PolygonMaterial("green", new Vector3(0.2f, 0.5f, 0.1f)), mesh.Materials[0]);
        Assert.Equal(new Vector2(1, 1), mesh.Uvs[0].Values.Span[2]);
        Assert.Equal(new Vector4(0.9f, 0.9f, 0.9f, 0.25f), mesh.Colours[0].Values.Span[1]);
        Assert.Equal(Vector3.UnitZ, mesh.Normals.Span[3]);
        Assert.True(mesh.Marks[0].Faces.Span[0]);
        Assert.Equal(new PolygonNode("socket.a", Vector3.UnitZ, new Quaternion(0, 0, 0.6f, 0.8f), 2), mesh.Nodes[0]);
    }

    [Fact]
    public void AListAndBase64_GiveTheSameMesh()
    {
        string packed = Leaf.Replace("[0,0,0, 1,0,0, 1,1,0, 0,1,0.5]", Base64<float>(0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0.5f))
            .Replace("[0,1,2,3]", Base64<int>(0, 1, 2, 3))
            .Replace("[0,0, 1,0, 1,1, 0,1]", Base64<float>(0, 0, 1, 0, 1, 1, 0, 1))
            .Replace("\"faces\": [0]", "\"faces\": " + Base64<int>(0));

        Assert.NotEqual(Leaf, packed);
        Assert.Equal(Write(Read(Leaf)), Write(Read(packed)));
    }

    [Fact]
    public void AShadeStepOnRoundedNormals_IsWrittenAndReadAgain()
    {
        const string Coloured = """, "colours": [{ "name": "Col", "values": [1,1,1,1, 1,1,1,1, 1,1,1,1] }]""";
        const string Steps = """, "steps": [{ "do": "shade", "distance": 1, "rounded": true }]""";

        PolygonMeshFile again = PolygonMeshFile.Read(Write(Read(Triangle + Coloured + Steps)));

        Assert.Equal(new ShadeStep(32, 1, 0, Rounded: true), Assert.Single(again.Steps));
    }

    [Fact]
    public void ATurn_StaysTheSameToTheBit_HoweverOftenItIsWritten()
    {
        var dice = new Random(5);
        string Turn()
        {
            Quaternion turn = Quaternion.Normalize(new(Next(), Next(), Next(), Next()));
            return FormattableString.Invariant($"[{turn.X * 1.004f:R}, {turn.Y * 1.004f:R}, {turn.Z:R}, {turn.W:R}]");
        }

        string nodes = string.Join(
            ", ",
            Enumerable.Range(0, 1000).Select(i => $$"""{ "name": "n{{i}}", "place": [0,0,0], "turn": {{Turn()}} }""")
        );
        byte[] written = Write(Read($"{Triangle}, \"nodes\": [{nodes}]"));

        Assert.Equal(written, Write(PolygonMeshFile.Read(written)));

        float Next() => (float)((dice.NextDouble() * 2) - 1);
    }

    [Fact]
    public void WhatCouldNotBeReadAgain_IsNotWritten()
    {
        PolygonMesh far = Polygons.Of([new(1e6f, 0, 0), new(1_000_001, 0, 0), new(1e6f, 1, 0)], [0, 1, 2]);
        PolygonMeshFile file = Read(Leaf);

        Assert.Throws<ModelLimitExceededException>(() => new PolygonMeshFile(far, []).Write(Stream.Null));
        Assert.Throws<ModelLimitExceededException>(() => file.Write(Stream.Null, new PolygonLimits { MaxFileBytes = 100 }));
        file.Write(Stream.Null, new PolygonLimits { MaxFileBytes = Write(file).Length });
    }

    [Fact]
    public void WrittenAndReadAgain_IsTheSameToTheBit()
    {
        // The next value above a third, the smallest number there is, and a zero with a sign.
        float[] odd = [MathF.BitIncrement(1f / 3), float.Epsilon, -0f, 1, 0, 0, 1, 1, 0];
        string steps =
            """, "steps": [{ "do": "evenNormals", "passes": 3, "materials": ["a"], "rounded": true }, { "do": "soften" }, { "do": "reduce", "triangles": 9 }]""";
        PolygonMeshFile file = Read(Triangle.Replace("[0,0,0, 1,0,0, 1,1,0]", Base64(odd)) + steps);

        byte[] written = Write(file);
        PolygonMeshFile again = PolygonMeshFile.Read(written);

        Assert.Equal(odd.Select(BitConverter.SingleToInt32Bits), Floats(again.Mesh).Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(written, Write(again));
        Assert.Equal(3, again.Steps.Count);
        Assert.Equal(new ReduceStep(9), again.Steps[2]);
        Assert.True(Assert.IsType<EvenNormalsStep>(again.Steps[0]).Rounded);
        Assert.Equal(Write(Read(Leaf)), Write(PolygonMeshFile.Read(Write(Read(Leaf)))));

        static IEnumerable<float> Floats(PolygonMesh mesh) => mesh.Points.ToArray().SelectMany(p => new[] { p.X, p.Y, p.Z });
    }

    [Fact]
    public void Steps_KeepTheirOrderAndTheirUsualValues()
    {
        PolygonMeshFile file = Read(
            Leaf
                + """
                , "steps": [{ "do": "shade", "distance": 0.02, "least": 0.5 }, { "do": "evenNormals" },
                  { "do": "soften", "levels": 2, "clamp": ["UVMap"] }]
                """
        );

        Assert.Equal(new ShadeStep(32, 0.02f, 0.5f), file.Steps[0]);
        var even = Assert.IsType<EvenNormalsStep>(file.Steps[1]);
        Assert.Equal((2, "green", false), (even.Passes, Assert.Single(even.Materials), even.Rounded));
        var soften = Assert.IsType<SoftenStep>(file.Steps[2]);
        Assert.Equal((2, "UVMap"), (soften.Levels, Assert.Single(soften.Clamp)));
    }

    [Theory]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": [0,1,4,3]", "corners[2]", "from 0 to 3")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": [0,1,-1,3]", "corners[2]", "from 0 to 3")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": [0,1,1.5,3]", "corners[2]", "whole")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": [0,1,2,1]", "corners[3]", "point 1 twice")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": \"AAAA\"", "corners", "4 bytes for each")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": \"?\"", "corners", "no base64")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": \"\\ud800\"", "corners", "Unicode")]
    [InlineData("\"corners\": [0,1,2,3]", "\"corners\": 7", "corners", "a list")]
    [InlineData("\"sizes\": [4]", "\"sizes\": [3]", "sizes", "have 3 corners, but 'corners' has 4")]
    [InlineData("\"sizes\": [4]", "\"sizes\": [2, 2]", "sizes[0]", "from 3 to")]
    [InlineData("\"sizes\": [4]", "\"sizes\": []", "sizes", "one face")]
    [InlineData("1,1,0, 0,1,0.5]", "1,1,0, 0,1]", "points", "3 numbers for each point")]
    [InlineData("0,1,0.5]", "0,1,1e39]", "points[11]", "a number")]
    [InlineData("0,1,0.5]", "0,1,\"x\"]", "points[11]", "a number")]
    [InlineData("0,1,0.5]", "0,1,null]", "points[11]", "a number")]
    [InlineData("1,0, 1,1, 0,1]", "1,0, 1,1]", "uvs[0].values", "8 numbers are expected")]
    [InlineData("0.7,0.7,0.7,0.5]", "0.7,0.7,0.7]", "colours[0].values", "4 numbers for each corner")]
    [InlineData("\"normals\": [0,0,1, ", "\"normals\": [", "normals", "12 numbers are expected")]
    [InlineData("\"faceMaterials\": [0]", "\"faceMaterials\": [1]", "faceMaterials[0]", "from 0 to 0")]
    [InlineData("\"faceMaterials\": [0]", "\"faceMaterials\": [0,0]", "faceMaterials", "1 numbers are expected")]
    [InlineData("\"faces\": [0]", "\"faces\": [1]", "marks[0].faces[0]", "from 0 to 0")]
    [InlineData("[0.2, 0.5, 0.1]", "[0.2, 0.5]", "materials[0].colour", "3 to 3")]
    [InlineData("[0.2, 0.5, 0.1]", "[0.2, 0.5, 2]", "materials[0].colour[2]", "0 to 1")]
    [InlineData("[0,0,0.6,0.8]", "[0,0,0,0]", "nodes[0].turn", "length 1")]
    [InlineData("\"scale\": 2", "\"scale\": 0", "nodes[0].scale", "out of range")]
    [InlineData("\"name\": \"socket.a\"", "\"name\": \"\"", "nodes[0].name", "a name of 1 to")]
    [InlineData("\"version\": 1", "\"version\": 2", "version", "1 to 1")]
    [InlineData("\"uvs\"", "\"uv\"", "uv", "the nearest is 'uvs'")]
    [InlineData("\"place\"", "\"plase\"", "nodes[0].plase", "the nearest is 'place'")]
    public void AWrongFile_IsRefusedAtItsPlace(string right, string wrong, string place, string says)
    {
        Assert.Contains(right, Leaf, StringComparison.Ordinal);

        var error = Assert.Throws<MalformedFileException>(() => Read(Leaf.Replace(right, wrong)));

        Assert.StartsWith(place + ": ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(2e6f)]
    public void ANumberInBase64ThatIsNone_IsRefusedAtItsPlace(float wrong)
    {
        string packed = Leaf.Replace("[0,0,0, 1,0,0, 1,1,0, 0,1,0.5]", Base64<float>(0, 0, 0, 1, 0, 0, 1, wrong, 0, 0, 1, 0));

        var error = Assert.Throws<MalformedFileException>(() => Read(packed));

        Assert.StartsWith("points[7]: ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "do": "sofen" }""", "steps[0].do", "the nearest is 'soften'")]
    [InlineData("""{ "levels": 1 }""", "steps[0]", "'do' is missing")]
    [InlineData("""{ "do": "soften", "level": 1 }""", "steps[0].level", "'levels'")]
    [InlineData("""{ "do": "soften", "levels": 1.5 }""", "steps[0].levels", "whole")]
    [InlineData("""{ "do": "soften", "levels": 4 }""", "steps[0].levels", "1 to 3")]
    [InlineData("""{ "do": "soften", "clamp": ["UVMab"] }""", "steps[0].clamp[0]", "'UVMap'")]
    [InlineData("""{ "do": "evenNormals", "materials": ["gren"] }""", "steps[0].materials[0]", "'green'")]
    [InlineData("""{ "do": "shade" }""", "steps[0]", "'distance' is missing")]
    [InlineData("""{ "do": "shade", "distance": 1, "rays": 1025 }""", "steps[0].rays", "1 to 1024")]
    [InlineData("""{ "do": "reduce" }""", "steps[0]", "'triangles' is missing")]
    [InlineData("""{ "do": "reduce", "share": 0 }""", "steps[0].share", "allowed is 0.000001 to 1")]
    [InlineData("""{ "do": "reduce", "share": 0.5, "triangles": 4 }""", "steps[0].triangles", "one of them is expected")]
    [InlineData("""{ "do": "reduce", "share": 0.5, "only": "x" }""", "steps[0].only", "no faces are marked")]
    [InlineData("""{ "do": "reduce", "share": 0.5, "but": "x" }""", "steps[0].but", "no faces are marked")]
    public void AWrongStep_IsRefusedAtItsPlace(string step, string place, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() => Read(Leaf + ", \"steps\": [" + step + "]"));

        Assert.StartsWith(place + ": ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShadingWithoutAColourLayer_IsRefused()
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            Read(Triangle + """, "steps": [{ "do": "shade", "distance": 1 }]""")
        );

        Assert.StartsWith("steps[0]: there is no layer in 'colours'", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nodes", """{ "name": "a", "place": [0,0,0] }, { "name": "a", "place": [0,0,0] }""")]
    [InlineData("marks", """{ "name": "a", "faces": [] }, { "name": "a", "faces": [] }""")]
    [InlineData("uvs", """{ "name": "a", "values": [0,0, 0,0, 0,0] }, { "name": "a", "values": [0,0, 0,0, 0,0] }""")]
    public void ANameGivenTwice_IsRefused(string list, string items)
    {
        var error = Assert.Throws<MalformedFileException>(() => Read(Triangle + $", \"{list}\": [{items}]"));

        Assert.StartsWith(list + "[1].name: ", error.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, PolygonLimits, bool> Limits =>
        new()
        {
            {
                "the file",
                new() { MaxFileBytes = 100 },
                true
            },
            {
                "points",
                new() { MaxPoints = 3 },
                true
            },
            {
                "materials",
                new() { MaxMaterials = 0 },
                false
            },
            {
                "uvs",
                new() { MaxUvLayers = 0 },
                false
            },
            {
                "colours",
                new() { MaxColourLayers = 0 },
                false
            },
            {
                "marks",
                new() { MaxMarks = 0 },
                false
            },
            {
                "nodes",
                new() { MaxNodes = 0 },
                false
            },
            {
                "steps",
                new() { MaxSteps = 0 },
                false
            },
            {
                "steps[0].levels",
                new() { MaxLevels = 1 },
                false
            },
        };

    [Theory]
    [MemberData(nameof(Limits))]
    public void WhatIsPastALimit_IsRefusedByItsName(string place, PolygonLimits limits, bool isSize)
    {
        string file = Leaf + """, "steps": [{ "do": "soften", "levels": 2 }]""";
        Read(file);

        var error = Assert.ThrowsAny<FileFormatException>(() => Read(file, limits));

        Assert.StartsWith(place, error.Message, StringComparison.Ordinal);
        Assert.Equal(isSize, error is ModelLimitExceededException);
    }

    [Fact]
    public void AStop_IsHeard()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => Read(Leaf, cancellationToken: stop.Token));
        Assert.Throws<OperationCanceledException>(() => Read(Leaf).Write(Stream.Null, cancellationToken: stop.Token));
        Assert.Throws<OperationCanceledException>(() => Read(Leaf).Mesh.ToModel(stop.Token));
    }

    [Fact]
    public void AsAModel_ItStandsUprightWithItsNodes()
    {
        Model model = Read(Leaf).Mesh.ToModel();

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal([0u, 1, 2, 0, 2, 3], primitive.Indices.ToArray());
        Assert.Equal(new Vector3(0, 0.5f, -1), primitive.Positions.Span[3]);
        Assert.Equal(Vector3.UnitY, primitive.Normals.Span[0]);
        Assert.Equal(new Vector2(1, 0), primitive.TexCoords[0].Span[2]);
        Assert.Equal(1, primitive.Colors.Span[2].W);
        Assert.Equal(["leaf", "socket.a"], model.Nodes.Select(node => node.Name));
        // The node looks along its own X, turned about Z by 73.7 degrees and twice as large.
        Vector3 end = Vector3.Transform(Vector3.UnitX, model.WorldTransform(1));
        Assert.True(Vector3.Distance(new Vector3(0.56f, 1, -1.92f), end) < 1e-5f, end.ToString());
    }

    [Fact]
    public void AMeshThatDoesNotFit_IsRefusedBeforeItIsWritten()
    {
        PolygonMesh mesh = Read(Triangle).Mesh;
        var wrong = new PolygonMesh
        {
            Name = "wrong",
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = new[] { 0, 1, 3 },
            Materials = mesh.Materials,
        };

        var error = Assert.Throws<ArgumentException>(() => Write(new PolygonMeshFile(wrong, [])));

        Assert.Contains("there is no point 3", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => wrong.ToModel());
    }
}

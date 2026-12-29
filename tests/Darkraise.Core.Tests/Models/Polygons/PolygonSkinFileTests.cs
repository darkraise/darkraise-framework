using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Bones, weights and the opening of a model in a mesh file.</summary>
public sealed class PolygonSkinFileTests
{
    private const string Bones = """
        "bones": [{ "name": "hip", "place": [0,0,1] }, { "name": "knee", "parent": "hip", "place": [0,0.5,1], "turn": [0,0,0.6,0.8] }]
        """;

    private const string Weights =
        """ "weights": { "bones": [0,0,0,0, 1,0,0,0, 0,1,0,0], "values": [1,0,0,0, 1,0,0,0, 0.75,0.25,0,0] } """;

    private const string Bent = $"{Triangle}, {Bones}, {Weights}";

    [Fact]
    public void AFileWithBones_HoldsWhatItSays()
    {
        PolygonSkin skin = Read(Bent).Mesh.Skin!;

        Assert.Equal(
            [
                new PolygonBone("hip", -1, Vector3.UnitZ, Quaternion.Identity),
                new PolygonBone("knee", 0, new Vector3(0, .5f, 1), new Quaternion(0, 0, .6f, .8f)),
            ],
            skin.Bones
        );
        Assert.Equal("Armature", skin.Armature);
        Assert.Equal([0, 1, 0], skin.Weights.ToArray().Select(at => (int)at.Joint0));
        Assert.Equal(new JointInfluences(0, 1, 0, 0, new Vector4(.75f, .25f, 0, 0)), skin.Weights.Span[2]);
    }

    [Fact]
    public void WrittenAndReadAgain_BonesAndWeightsAreTheSameToTheBit()
    {
        var dice = new Random(3);
        PolygonBone[] bones =
        [
            .. Enumerable
                .Range(0, 60)
                // Each hangs on the next, so that a bone stands before the one it hangs on.
                .Select(i => new PolygonBone($"b{i}", i == 59 ? -1 : i + 1, new Vector3(Next(), Next(), Next()), Turn())),
        ];
        PolygonMesh grid = Grid(20, 20);
        var mix = new SkinMix();
        JointInfluences[] weights =
        [
            .. Enumerable
                .Range(0, grid.Points.Length)
                .Select(i =>
                {
                    for (int n = 0; n < i % 7; n++)
                        mix.Add((ushort)dice.Next(60), dice.NextDouble());
                    return mix.Take();
                }),
        ];
        var file = new PolygonMeshFile(
            With(
                grid,
                new PolygonSkin
                {
                    Bones = bones,
                    Armature = "rig.01",
                    Weights = weights,
                }
            ),
            []
        );

        byte[] written = Write(file);
        PolygonMeshFile again = PolygonMeshFile.Read(written);

        Assert.Equal(bones, again.Mesh.Skin!.Bones);
        Assert.Equal("rig.01", again.Mesh.Skin.Armature);
        Assert.Equal(weights, again.Mesh.Skin.Weights.ToArray());
        Assert.Equal(written, Write(again));

        float Next() => (float)((dice.NextDouble() * 2) - 1) * 3;
        Quaternion Turn() => Quaternion.Normalize(new Quaternion(Next(), Next(), Next(), Next()));
    }

    [Fact]
    public void BonesWithoutWeights_MoveNoPoint()
    {
        PolygonMesh mesh = Read($"{Triangle}, {Bones}").Mesh;

        mesh.Check();
        Assert.Equal(3, mesh.Skin!.Unweighted);
        Assert.Equal(2, PolygonMeshFile.Read(Write(new PolygonMeshFile(mesh, []))).Mesh.Skin!.Bones.Count);
    }

    [Theory]
    [InlineData("\"parent\": \"hip\"", "\"parent\": \"hips\"", "bones[1].parent", "the nearest is 'hip'")]
    [InlineData("\"parent\": \"hip\"", "\"parent\": \"knee\"", "bones[1].parent", "over its parents")]
    [InlineData("\"name\": \"hip\",", "\"name\": \"hip\", \"parent\": \"knee\",", "bones[0].parent", "over its parents")]
    [InlineData("\"name\": \"knee\"", "\"name\": \"hip\"", "bones[1].name", "this name already")]
    [InlineData("\"name\": \"hip\",", "", "bones[0]", "'name' is missing")]
    [InlineData("\"name\": \"hip\", \"place\": [0,0,1]", "\"name\": \"hip\"", "bones[0]", "'place' is missing")]
    [InlineData("[0,0,1] }, {", "[0,0,2e6] }, {", "bones[0].place[2]", "out of range")]
    [InlineData("[0,0,0.6,0.8]", "[0,0,0.6,0.6]", "bones[1].turn", "length 1")]
    [InlineData("\"turn\"", "\"scale\"", "bones[1].scale", "not known")]
    [InlineData("0,1,0,0], \"values\"", "0,2,0,0], \"values\"", "weights.bones[9]", "from 0 to 1")]
    [InlineData("0,1,0,0], \"values\"", "0,1,0], \"values\"", "weights.bones", "12 numbers are expected")]
    [InlineData("0.75,0.25,0,0]", "0.75,0.25,0]", "weights.values", "4 numbers for each point")]
    [InlineData("0.75,0.25,0,0]", "0.75,0.2,0,0]", "weights.values[8]", "sum to 1")]
    [InlineData("0.75,0.25,0,0]", "1.25,-0.25,0,0]", "weights.values[8]", "from 0 to 1")]
    [InlineData("0.75,0.25,0,0]", "0.75,0.75,0,0]", "weights.values[8]", "more than 1")]
    [InlineData("\"bones\": [0", "\"bone\": [0", "weights.bone", "the nearest is 'bones'")]
    public void WrongBonesAndWeights_AreRefusedAtTheirPlace(string right, string wrong, string place, string says)
    {
        Read(Bent);
        Assert.Contains(right, Bent, StringComparison.Ordinal);

        var error = Assert.Throws<MalformedFileException>(() => Read(Bent.Replace(right, wrong)));

        Assert.StartsWith(place + ":", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WeightsWithoutBones_AndTooManyBones_AreRefused()
    {
        Assert.StartsWith("weights:", Assert.Throws<MalformedFileException>(() => Read($"{Triangle}, {Weights}")).Message);
        string above = $"{Triangle}, \"armature\": \"rig\"";
        Assert.StartsWith("armature:", Assert.Throws<MalformedFileException>(() => Read(above)).Message);
        Assert.StartsWith(
            "bones:",
            Assert.Throws<MalformedFileException>(() => Read(Bent, new PolygonLimits { MaxBones = 1 })).Message
        );
        // Sixteen thousand numbers for three points: refused by their count, before one is looked at.
        string many = Bent.Replace("[1,0,0,0, 1,0,0,0, 0.75,0.25,0,0]", Base64(new float[16_000]));
        Assert.StartsWith("weights.values:", Assert.Throws<ModelLimitExceededException>(() => Read(many)).Message);
    }

    [Fact]
    public void AModel_IsOpenedApart_AndWithoutTheMeshesThatAreLeft()
    {
        string folder = Directory.CreateTempSubdirectory("polygon-skin").FullName;
        try
        {
            using (FileStream glb = File.Create(Path.Combine(folder, "two.glb")))
                GlbWriter.Write(Two(), glb);

            Assert.Equal(8, Open("").Points.Length);
            Assert.Equal(12, Open(""", "apart": true""").Points.Length);
            Assert.Equal(8, Open(""", "apart": "weights" """).Points.Length);
            Assert.Throws<MalformedFileException>(() => Open(""", "apart": "wide" """));
            Assert.Equal(6, Open(""", "apart": true, "leave": ["gun"]""").Points.Length);
            string wrong = Assert.Throws<MalformedFileException>(() => Open(""", "leave": ["gum"]""")).Message;
            Assert.StartsWith("leave[0]:", wrong);
            Assert.Contains("'gun'", wrong);
            Assert.StartsWith("bones:", Assert.Throws<MalformedFileException>(() => Open($", {Bones}")).Message);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        PolygonMesh Open(string more)
        {
            string path = Path.Combine(folder, "file.json");
            File.WriteAllText(path, $$"""{ "version": 1, "model": "two.glb"{{more}} }""");
            return PolygonMeshFile.Read(path).Mesh;
        }
    }

    [Theory]
    [InlineData("\"apart\": true", "apart:")]
    [InlineData("\"leave\": []", "leave:")]
    public void ApartAndLeave_AreForAModelAlone(string key, string place) =>
        Assert.StartsWith(place, Assert.Throws<MalformedFileException>(() => Read($"{Triangle}, {key}")).Message);

    [Fact]
    public void AModelWithOddNamesAndNumbers_IsWrittenSoThatItIsReadAgain()
    {
        string letters = new('m', PolygonMeshFile.LongestName);
        // The two hundredth letter is the first half of a pair.
        string cut = new string('m', PolygonMeshFile.LongestName - 1) + "\U0001F600";
        MeshPrimitive[] parts =
        [
            .. Enumerable
                .Range(0, 4)
                .Select(i => new MeshPrimitive
                {
                    Positions = new Vector3[] { new(i, 0, 0), new(i, 1, 0), new(i, 0, 1) },
                    TexCoords = [new Vector2[] { new(3e6f, -3e6f), new(float.NaN, 0), new(0, float.PositiveInfinity) }],
                    Colors = new Vector4[] { new(2e6f), new(float.NaN), Vector4.One },
                    Indices = new uint[] { 0, 1, 2 },
                    Material = i,
                }),
        ];
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Primitives = parts }],
            Materials =
            [
                new ModelMaterial { Name = letters, BaseColorFactor = new Vector4(float.NaN) },
                new ModelMaterial { Name = letters + "x" },
                new ModelMaterial { Name = cut },
                new ModelMaterial { Name = "\t" },
            ],
        };
        PolygonMesh mesh = PolygonModel.Open(model);

        PolygonMesh again = PolygonMeshFile.Read(Write(new PolygonMeshFile(mesh, []))).Mesh;

        Assert.Equal(4, again.Materials.Count);
        Assert.Equal(mesh.Materials.Select(material => material.Name), again.Materials.Select(material => material.Name));
        Assert.Equal(mesh.Uvs[0].Values.ToArray(), again.Uvs[0].Values.ToArray());
    }

    public static TheoryData<string, Func<PolygonMesh, PolygonMesh>> Unreadable =>
        new()
        {
            { "uvs", mesh => mesh.With(uvs: [new("a", new Vector2[] { new(2e6f, 0), default, default })]) },
            { "uvs", mesh => mesh.With(uvs: [new("a", new Vector2[3]), new("a", new Vector2[3])]) },
            {
                "uvs",
                mesh => mesh.With(uvs: [.. Enumerable.Range(0, 9).Select(i => new PolygonLayer<Vector2>($"{i}", new Vector2[3]))])
            },
            { "colours", mesh => mesh.With(colours: [new("a", new Vector4[] { new(float.NaN), default, default })]) },
            { "normals", mesh => mesh.With(normals: new Vector3[] { new(float.NegativeInfinity), default, default }) },
            { "materials", mesh => mesh.With(materials: [new PolygonMaterial(new string('a', 201), Vector3.One)]) },
            { "materials", mesh => mesh.With(materials: [new PolygonMaterial("a\n", Vector3.One)]) },
            { "materials", mesh => mesh.With(materials: [new PolygonMaterial("a\ud83d", Vector3.One)]) },
            { "materials", mesh => mesh.With(materials: [new PolygonMaterial("a", new Vector3(2))]) },
            { "nodes", mesh => mesh.With(nodes: [new PolygonNode("a", default, Quaternion.Identity, 0)]) },
            { "nodes", mesh => mesh.With(nodes: [new PolygonNode("a", default, default, 1)]) },
            { "nodes", mesh => mesh.With(nodes: [new PolygonNode("a", new Vector3(float.NaN), Quaternion.Identity, 1)]) },
            { "corners", mesh => Of(mesh.Points.ToArray(), [0, 1, 1]) },
            {
                "armature",
                mesh =>
                    mesh.With(
                        skin: new PolygonSkin
                        {
                            Bones = [new("a", -1, default, Quaternion.Identity)],
                            Armature = "",
                            Weights = new JointInfluences[3],
                        }
                    )
            },
        };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void WhatTheReaderWouldRefuse_IsNotWritten(string place, Func<PolygonMesh, PolygonMesh> spoil)
    {
        PolygonMesh mesh = spoil(Read(Triangle).Mesh);

        var error = Assert.Throws<ModelLimitExceededException>(() => Write(new PolygonMeshFile(mesh, [])));

        Assert.StartsWith(place, error.Message, StringComparison.Ordinal);
    }

    private static PolygonMesh With(PolygonMesh mesh, PolygonSkin skin) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            Skin = skin,
        };

    /// <summary>Two squares, each of two triangles that share no vertex; the second is the gun.</summary>
    private static Model Two()
    {
        var square = new MeshPrimitive
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            Indices = new uint[] { 0, 1, 2, 3, 4, 5 },
        };
        return new Model
        {
            Nodes =
            [
                new ModelNode { Name = "body", Mesh = 0 },
                new ModelNode
                {
                    Name = "gun",
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(5, 0, 0),
                },
            ],
            SceneRoots = [0, 1],
            Meshes = [new ModelMesh { Primitives = [square] }],
        };
    }
}

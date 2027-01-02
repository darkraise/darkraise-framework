using System.Numerics;
using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Dlender;

/// <summary><c>dlender mesh</c>, run in process on a crate with a five-sided lid and a vase with a rim and a seam.</summary>
public sealed class DlenderMeshTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-mesh-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("crate", 60, new[] { "wood", "iron.lid" }, new[] { "socket.handle", "socket.lock" })]
    [InlineData("vase", 399, new[] { "clay" }, new[] { "socket.flower" })]
    public void AMesh_GoesThroughItsSteps_ToMeshFbxAndPicture(string name, int triangles, string[] materials, string[] nodes)
    {
        (int code, JsonElement answer) = Run(
            "mesh",
            Made(name),
            "--out-mesh",
            In("out.json"),
            "--fbx",
            In("deep/out.fbx"),
            "--picture",
            In("out.png")
        );

        Assert.True(code == 0, answer.ToString());
        Assert.True(answer.GetProperty("ok").GetBoolean());
        Assert.Equal(name, answer.GetProperty("name").GetString());
        Assert.Equal(triangles, answer.GetProperty("triangles").GetInt32());
        Assert.Equal(materials, answer.GetProperty("materials").EnumerateObject().Select(material => material.Name));
        Assert.Equal(nodes, Texts(answer.GetProperty("nodes")));
        Assert.Equal(
            ["read", "soften", "evenNormals", "shade", "reduce", "measure", "write", "picture"],
            answer.GetProperty("steps").EnumerateObject().Select(step => step.Name)
        );

        PolygonMesh mesh = PolygonMeshFile.Read(In("out.json")).Mesh;
        Assert.Equal(answer.GetProperty("faces").GetInt32(), mesh.Sizes.Length);
        Assert.Equal(answer.GetProperty("points").GetInt32(), mesh.Points.Length);
        Assert.Equal(mesh.Corners.Length, mesh.Normals.Length);
        float[] shade = [.. mesh.Colours[0].Values.ToArray().Select(colour => colour.X)];
        Assert.True(shade.Min() < 0.8f && shade.Max() == 1, $"shade from {shade.Min()} to {shade.Max()}");

        Model model = ReadFbx(In("deep/out.fbx"));
        Assert.Equal([name, .. nodes], model.Nodes.Select(node => node.Name));
        Assert.Equal(materials, model.Materials.Select(material => material.Name));
        Assert.Equal(triangles, Assert.Single(model.Meshes).Primitives.Sum(part => part.Indices.Length / 3));

        using PixelBuffer picture = Open(In("out.png"));
        ReadOnlySpan<byte> corner = picture.GetRow(0, 0)[..4];
        Assert.True(corner[0] > 200 && corner[3] == 255, "the ground is light");
        ReadOnlySpan<byte> middle = picture.GetRow(0, picture.Height / 2).Slice(picture.Width / 2 * 4, 4);
        Assert.True(middle[0] < 200, "the mesh stands in the middle");
    }

    [Fact]
    public void AMeshWithBones_BringsThemToFbxAndGlb_AndTheAnswerNamesThem()
    {
        string file = Write(
            "flag.json",
            """
            { "version": 1, "name": "flag", "points": [0, 0, 0, 1, 0, 0, 1, 0, 1, 0, 0, 1], "sizes": [4], "corners": [0, 1, 2, 3],
              "materials": [{ "name": "cloth", "colour": [1, 1, 1] }], "armature": "rig",
              "bones": [{ "name": "pole", "place": [0, 0, 0] }, { "name": "cloth", "parent": "pole", "place": [0.5, 0, 0.5] }],
              "weights": { "bones": [0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0],
                           "values": [1, 0, 0, 0, 1, 0, 0, 0, 0.75, 0.25, 0, 0, 0, 0, 0, 0] } }
            """
        );

        (int code, JsonElement answer) = Run("mesh", file, "--fbx", In("flag.fbx"), "--glb", In("flag.glb"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(["pole", "cloth"], Texts(answer.GetProperty("bones")));
        Assert.Equal(1, answer.GetProperty("unweighted").GetInt32());
        Assert.Equal(["fbx", "glb"], answer.GetProperty("files").EnumerateObject().Select(f => f.Name));
        foreach (Model model in new[] { ReadFbx(In("flag.fbx")), ReadGlb(In("flag.glb")) })
        {
            PolygonSkin skin = PolygonModel.Open(model).Skin!;
            Assert.Equal(["pole", "cloth"], skin.Bones.Select(bone => bone.Name));
            Assert.Equal(1, skin.Unweighted);
            Assert.Equal("rig", skin.Armature);
        }

        (_, JsonElement without) = Run("mesh", Made("crate"));
        Assert.False(without.TryGetProperty("bones", out _) || without.TryGetProperty("unweighted", out _));
    }

    internal const string Flag = """
        "version": 1, "name": "flag", "points": [0, 0, 0, 1, 0, 0, 1, 0, 1, 0, 0, 1], "sizes": [4], "corners": [0, 1, 2, 3],
        "materials": [{ "name": "cloth", "colour": [1, 1, 1] }],
        "bones": [{ "name": "pole", "place": [0, 0, 0] }, { "name": "cloth", "parent": "pole", "place": [0.5, 0, 0.5] }],
        "weights": { "bones": [0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0],
                     "values": [1, 0, 0, 0, 1, 0, 0, 0, 0.75, 0.25, 0, 0, 1, 0, 0, 0] },
        "clips": [
          { "name": "wave", "rate": 25, "frames": 2, "bones": {
            "cloth": { "turns": [0, 0, 0, 1, 0, 0, 0.6, 0.8], "places": [0.5, 0, 0.5, 0.5, 0.1, 0.5] } } },
          { "name": "still", "rate": 25, "frames": 51 }]
        """;

    [Fact]
    public void Clips_GoIntoFbxAndGlb_AndEachIntoAFileOfItsOwn()
    {
        string file = Write("flag.json", $"{{ {Flag} }}");

        (int code, JsonElement answer) = Run(
            "mesh",
            file,
            "--fbx",
            In("flag.fbx"),
            "--glb",
            In("flag.glb"),
            "--clips",
            In("one/flag.fbx"),
            "--out-mesh",
            In("out.json")
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(
            ["""{"name":"wave","seconds":0.04,"frames":2}""", """{"name":"still","seconds":2,"frames":51}"""],
            answer.GetProperty("clips").EnumerateArray().Select(clip => JsonSerializer.Serialize(clip))
        );
        Assert.Equal(
            ["mesh", "fbx", "glb", "clips.wave", "clips.still"],
            answer.GetProperty("files").EnumerateObject().Select(one => one.Name)
        );
        Assert.Equal(["flag@still.fbx", "flag@wave.fbx"], Directory.GetFiles(In("one")).Select(Path.GetFileName).Order());
        foreach (Model model in new[] { ReadFbx(In("flag.fbx")), ReadGlb(In("flag.glb")) })
        {
            PolygonMesh read = PolygonModel.Open(model, options: new PolygonModelOptions { Clips = ["*"] });
            Assert.Equal([("wave", 25.0, 2), ("still", 25.0, 51)], read.Clips.Select(one => (one.Name, one.Rate, one.Frames)));
        }

        Model alone = ReadFbx(In("one/flag@wave.fbx"));
        Assert.Empty(alone.Meshes);
        Assert.Equal("wave", Assert.Single(alone.Animations).Name);
        (code, answer) = Run("mesh", file, "--clips", In("two/flag.fbx"), "--humanoid");
        Assert.True(code == 0, answer.ToString());
        Assert.Single(ReadFbx(In("two/flag@wave.fbx")).Meshes);
        (code, answer) = Run("mesh", file, "--humanoid");
        Assert.Equal(2, code);
        Assert.Contains("--clips", Texts(answer.GetProperty("errors"))[0], StringComparison.Ordinal);
        Assert.Equal(["wave", "still"], PolygonMeshFile.Read(In("out.json")).Mesh.Clips.Select(one => one.Name));
        Assert.False(Run("mesh", Made("crate")).Answer.TryGetProperty("clips", out _));
    }

    [Fact]
    public void AClipFile_IsNeverWrittenOverAnotherOne_NorUnderANameThatIsNone()
    {
        Refused("is a file that is read", In("flag.fbx"), Write("flag@wave.fbx", $"{{ {Flag} }}"));
        Refused("written for something else", In("flag.fbx"), Write("a.json", $"{{ {Flag} }}"), "--fbx", In("flag@still.fbx"));
        Refused("written for something else", In("flag.fbx"), Write("b.json", $"{{ {Flag.Replace("still", "WAVE")} }}"));
        Refused("the mesh has none", In("flag.fbx"), Made("crate"));
        foreach (string name in new[] { "Rig|wave", "up/wave", "con", "wave.", "a:b" })
            Refused("no file can be named", In("flag.fbx"), Write("c.json", $"{{ {Flag.Replace("still", name)} }}"));
        Assert.DoesNotContain("flag@still.fbx", Directory.GetFiles(_folder).Select(Path.GetFileName));

        void Refused(string said, string clips, string mesh, params string[] more)
        {
            (int code, JsonElement answer) = Run(["mesh", mesh, "--clips", clips, .. more]);
            Assert.Equal(2, code);
            Assert.Contains(said, Texts(answer.GetProperty("errors"))[0], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WhatAStepTakesFromAClip_IsTold()
    {
        string file = Write("flag.json", $"{{ {Flag}, \"steps\": [{{ \"do\": \"bones\", \"merge\": [\"cloth\"] }}] }}");

        (int code, JsonElement answer) = Run("mesh", file);

        Assert.True(code == 0, answer.ToString());
        string note = Assert.Single(Texts(answer.GetProperty("notes")));
        Assert.Contains("'wave'", note, StringComparison.Ordinal);
        Assert.Contains("'cloth'", note, StringComparison.Ordinal);
    }

    [Fact]
    public void AClipThatIsLookedAt_IsInTheAnswer()
    {
        string file = Write(
            "flag.json",
            $"{{ {Flag}, \"steps\": [{{ \"do\": \"check\", \"clip\": \"wave\", \"speed\": 0.5 }}] }}"
        );

        (int code, JsonElement answer) = Run("mesh", file);

        Assert.True(code == 0, answer.ToString());
        JsonElement check = Assert.Single(answer.GetProperty("checks").EnumerateArray());
        Assert.Equal(("wave", 0.04, 0.5), (Text("clip"), check.GetProperty("seconds").GetDouble(), Number("speed")));
        Assert.False(check.GetProperty("loop").GetProperty("closed").GetBoolean());
        Assert.Equal("cloth", check.GetProperty("loop").GetProperty("bone").GetString());
        Assert.Equal(0, check.GetProperty("torn").GetProperty("edges").GetInt32());
        Assert.Contains("no bone has 'foot' in its name", Texts(check.GetProperty("notes")).First(), StringComparison.Ordinal);
        Assert.False(Run("mesh", Made("crate")).Answer.TryGetProperty("checks", out _));

        string? Text(string name) => check.GetProperty(name).GetString();
        double Number(string name) => check.GetProperty(name).GetDouble();
    }

    [Fact]
    public void AFinishedModel_BecomesASmallerOne_WithPicturesOfItsOwn()
    {
        string file = Write("chair.json", ChairSteps(Chair("chair.glb"), 300));

        (int code, JsonElement answer) = Run(
            "mesh",
            file,
            "--fbx",
            In("chair.fbx"),
            "--colour",
            In("chair-colour.png"),
            "--normals",
            In("chair-normals.png"),
            "--mask",
            In("chair-mask.png")
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(["fbx", "colour", "normals", "mask"], answer.GetProperty("files").EnumerateObject().Select(f => f.Name));
        Assert.InRange(answer.GetProperty("triangles").GetInt32(), 200, 300);
        Assert.Equal(0, answer.GetProperty("openEdges").GetInt32());
        Assert.InRange(answer.GetProperty("edges").GetInt32(), 300, 450);
        Assert.InRange(answer.GetProperty("inward").GetDouble(), 0, 0.01);
        Model model = ReadFbx(In("chair.fbx"));
        PolygonMesh back = PolygonModel.Open(model);
        Assert.Equal(
            (0f, 0.9f),
            (MathF.Round(back.Points.ToArray().Min(p => p.Z), 5), MathF.Round(back.Points.ToArray().Max(p => p.Z), 5))
        );
        Assert.Single(back.Uvs);

        // The seat is red and all else blue, as in the source; and what the mask holds has a colour.
        using PixelBuffer colour = Open(In("chair-colour.png"));
        using PixelBuffer mask = Open(In("chair-mask.png"));
        Assert.Equal((128, 128), (colour.Width, colour.Height));
        (int red, int blue, int mixed) = (0, 0, 0);
        for (int i = 0; i < 128 * 128; i++)
        {
            ReadOnlySpan<byte> texel = colour.GetRow(0, i / 128).Slice(i % 128 * 4, 3);
            if (mask.GetRow(0, i / 128)[i % 128 * 4] == 0)
                continue;
            red += texel[0] > 250 && texel[2] < 5 ? 1 : 0;
            blue += texel[2] > 250 && texel[0] < 5 ? 1 : 0;
            mixed++;
        }

        Assert.True(red > 500 && blue > 500 && red + blue > mixed * 0.9, $"{red} red, {blue} blue of {mixed}");
    }

    [Fact]
    public void Views_AreWrittenOneByOne_OfAModelInItsPictures()
    {
        string chair = Write("chair.json", ChairSteps(Chair("chair.glb"), 300));
        Assert.Equal(0, Run("mesh", chair, "--fbx", In("small.fbx"), "--colour", In("small.png")).Code);
        string file = Write(
            "views.json",
            """
            { "version": 1, "model": "small.fbx", "pictures": { "colour": "small.png" }, "views": [
              { "name": "side", "turn": 90, "size": 64, "light": "flat", "parallel": true, "ground": "clear" },
              { "name": "top", "up": 90, "size": 32, "light": "flat" }] }
            """
        );

        (int code, JsonElement answer) = Run("mesh", file, "--picture", In("chair.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(["picture.side", "picture.top"], answer.GetProperty("files").EnumerateObject().Select(f => f.Name));
        Assert.False(File.Exists(In("chair.png")));
        using PixelBuffer side = Open(In("chair-side.png"));
        using PixelBuffer top = Open(In("chair-top.png"));
        Assert.Equal((64, 32), (side.Width, top.Width));
        Assert.Equal(0, side.GetRow(0, 0)[3]);
        ReadOnlySpan<byte> seat = top.GetRow(0, 16).Slice(16 * 4, 4);
        Assert.True(seat[0] > 240 && seat[2] < 20 && seat[3] == 255, "the seat is red from above");
        Assert.Equal(255, top.GetRow(0, 0)[3]);

        Assert.Equal(2, Run("mesh", file, "--picture", In("a.png"), "--fbx", In("a-TOP.png")).Code);
        File.Copy(In("small.png"), In("small-top.png"));
        Write("own.json", File.ReadAllText(file).Replace("small.png", "small-top.png"));
        Assert.Equal(2, Run("mesh", In("own.json"), "--picture", In("small.png")).Code);
    }

    [Fact]
    public void Views_ShowAPose_AndLeaveBacksOutWhenAsked()
    {
        // A square of 1 that stands upright and looks at -y, hung at its left side.
        string file = Write(
            "flag.json",
            """
            { "version": 1, "points": [0,0,0, 1,0,0, 1,0,1, 0,0,1], "sizes": [4], "corners": [0,1,2,3], "materials": [{ "name": "a" }],
              "bones": [{ "name": "pole", "place": [0,0,0] }], "weights": { "bones": [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0],
              "values": [1,0,0,0, 1,0,0,0, 1,0,0,0, 1,0,0,0] }, "views": [
              { "name": "rest", "size": 32, "light": "flat", "ground": "clear", "parallel": true, "backs": false },
              { "name": "turned", "size": 32, "light": "flat", "ground": "clear", "parallel": true, "pose": { "pole": ["z", 180] }, "backs": false },
              { "name": "behind", "size": 32, "light": "flat", "ground": "clear", "parallel": true, "pose": { "pole": ["z", 180] } },
              { "name": "on", "size": 32, "light": "flat", "ground": "clear", "parallel": true, "backs": false, "on": ["pole"], "fit": "front", "room": 1 },
              { "name": "bone", "size": 32, "light": "flat", "ground": "clear", "parallel": true, "pose": { "pole": ["z", 180] }, "backs": false, "bones": true }] }
            """
        );

        (int code, JsonElement answer) = Run("mesh", file, "--picture", In("flag.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(5, answer.GetProperty("files").EnumerateObject().Count());
        Assert.InRange(Shown("rest"), 400, 600);
        Assert.Equal(0, Shown("turned"));
        // Of the bone alone its joint is seen, a dot with its rim.
        Assert.InRange(Shown("bone"), 9, 40);
        Assert.Equal(Shown("rest"), Shown("behind"), 40.0);
        Assert.Equal(32 * 32, Shown("on"));

        int Shown(string view)
        {
            using PixelBuffer picture = Open(In($"flag-{view}.png"));
            int shown = 0;
            for (int y = 0; y < picture.Height; y++)
            {
                for (int x = 0; x < picture.Width; x++)
                    shown += picture.GetRow(0, y)[(x * 4) + 3] > 127 ? 1 : 0;
            }

            return shown;
        }
    }

    [Fact]
    public void AFailedModel_LeavesNoFile_AndTheModelIsNoTarget()
    {
        string chair = Chair("chair.glb");
        byte[] before = File.ReadAllBytes(chair);
        string wrong = Write("wrong.json", ChairSteps("chair.glb", 300).Replace("\"from\": \"source\"", "\"from\": \"sorce\""));
        string right = Write("right.json", ChairSteps("chair.glb", 300));
        string plain = Write("plain.json", """{ "version": 1, "model": "chair.glb" }""");

        Assert.Equal(1, Run("mesh", wrong, "--fbx", In("a.fbx"), "--colour", In("a.png")).Code);
        Assert.Equal(2, Run("mesh", right, "--colour", In("CHAIR.glb")).Code);
        (int code, JsonElement answer) = Run("mesh", plain, "--mask", In("a.png"));

        Assert.Equal(2, code);
        Assert.Contains("step bake", Texts(answer.GetProperty("errors"))[0], StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(chair));
        Assert.Equal(
            ["chair.glb", "plain.json", "right.json", "wrong.json"],
            Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName).Order()
        );
    }

    [Fact]
    public void WhatAModelNames_IsNoTargetEither_AndWhatIsMissingIsTold()
    {
        File.WriteAllText(
            In("sheet.obj"),
            "mtllib sheet.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0.5\nvt 0 0\nvt 1 0\nvt 0 1\nusemtl oak\nf 1/1 2/2 3/3\n"
        );
        File.WriteAllText(In("sheet.mtl"), "newmtl oak\nKd 1 1 1\nmap_Kd oak.png\n");
        string sheet = Write("sheet.json", """{ "version": 1, "model": "sheet.obj" }""");

        (int code, JsonElement answer) = Run("mesh", sheet, "--picture", In("seen.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Contains("oak.png", Assert.Single(Texts(answer.GetProperty("notes"))), StringComparison.Ordinal);
        File.Copy(In("seen.png"), In("oak.png"));
        byte[] before = File.ReadAllBytes(In("oak.png"));
        Assert.Equal(2, Run("mesh", sheet, "--picture", In("OAK.png")).Code);
        Assert.Equal(2, Run("mesh", sheet, "--out-mesh", In("sheet.mtl")).Code);
        Assert.Equal(before, File.ReadAllBytes(In("oak.png")));
        (code, answer) = Run("mesh", sheet, "--picture", In("seen.png"));
        Assert.True(code == 0, answer.ToString());
        Assert.False(answer.TryGetProperty("notes", out _));

        // A picture that is there and is none is told too, by what draws it.
        File.WriteAllBytes(In("oak.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
        (code, answer) = Run("mesh", sheet, "--picture", In("seen.png"));
        Assert.True(code == 0, answer.ToString());
        Assert.Single(Texts(answer.GetProperty("notes")));
    }

    [Fact]
    public void Steps_AreDoneInTheFilesOrder()
    {
        string shadeFirst = Write(
            "shade-first.json",
            Sheet("""{ "do": "shade", "rays": 4, "distance": 1, "least": 0 }, { "do": "soften", "levels": 1 }""")
        );
        string softenFirst = Write(
            "soften-first.json",
            Sheet("""{ "do": "soften", "levels": 1 }, { "do": "shade", "rays": 4, "distance": 1, "least": 0 }""")
        );

        (_, JsonElement one) = Run("mesh", shadeFirst);
        (_, JsonElement other) = Run("mesh", softenFirst);

        Assert.Equal(
            ["read", "shade", "soften", "measure", "write"],
            one.GetProperty("steps").EnumerateObject().Select(s => s.Name)
        );
        Assert.Equal(
            ["read", "soften", "shade", "measure", "write"],
            other.GetProperty("steps").EnumerateObject().Select(s => s.Name)
        );
        Assert.Empty(one.GetProperty("files").EnumerateObject());
        Assert.Equal("[0, 0, 0]", one.GetProperty("from").GetRawText());
        Assert.Equal("[1, 1, 0.5]", one.GetProperty("to").GetRawText());
    }

    [Fact]
    public void AMeshThatCannotGetSoSmall_SaysHowFarItGot()
    {
        string tetrahedron = """
            { "version": 1, "points": [0,0,0, 1,0,0, 0,1,0, 0,0,1], "sizes": [3,3,3,3], "corners": [0,2,1, 0,1,3, 1,2,3, 2,0,3],
              "materials": [{ "name": "green" }], "steps": [{ "do": "reduce", "triangles": 2 }] }
            """;

        (int code, JsonElement answer) = Run("mesh", Write("small.json", tetrahedron));

        Assert.Equal(0, code);
        Assert.Equal(4, answer.GetProperty("triangles").GetInt32());
        Assert.Contains(
            "4 triangles, 2 were asked for",
            Assert.Single(Texts(answer.GetProperty("notes"))),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("mesh")]
    [InlineData("mesh", "a.json", "b.json")]
    [InlineData("mesh", "front=a.png")]
    [InlineData("mesh", "a.json", "--fbx")]
    [InlineData("mesh", "a.json", "--out", "folder")]
    [InlineData("mesh", "a.json", "--fbx", "same", "--picture", "./same")]
    [InlineData("mesh", "a.json", "--sheet", "same", "--picture", "./same")]
    public void WrongArguments_Give2(params string[] arguments)
    {
        (int code, JsonElement answer) = Run(arguments);

        Assert.Equal(2, code);
        Assert.False(answer.GetProperty("ok").GetBoolean());
    }

    [Theory]
    [InlineData("""{ "do": "sofen", "levels": 1 }""", "steps[0].do", "soften")]
    [InlineData("""{ "do": "soften", "level": 1 }""", "steps[0].level", "levels")]
    [InlineData("""{ "do": "evenNormals", "passes": 1, "materials": ["gren"] }""", "steps[0].materials", "green")]
    public void AWrongStep_Gives1_ItsPlaceAndTheNearestName(string step, string place, string nearest)
    {
        (int code, JsonElement answer) = Run("mesh", Write("wrong.json", Sheet(step)));

        Assert.Equal(1, code);
        string error = Texts(answer.GetProperty("errors"))[0];
        Assert.Contains(place, error, StringComparison.Ordinal);
        Assert.Contains($"'{nearest}'", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("vase.json")]
    [InlineData("./VASE.json")]
    [InlineData("deep/")]
    public void ATargetThatIsTheMeshFileOrNoFile_Gives2_AndNothingIsLost(string target)
    {
        string mesh = Made("vase");
        byte[] before = File.ReadAllBytes(mesh);

        foreach (string option in new[] { "--out-mesh", "--fbx", "--picture", "--sheet", "--colour", "--normals", "--mask" })
        {
            (int code, JsonElement answer) = Run("mesh", mesh, option, In(target));

            Assert.Equal(2, code);
            Assert.False(answer.GetProperty("ok").GetBoolean());
        }

        Assert.Equal(2, Run("mesh", mesh, "--fbx", Path.GetPathRoot(mesh)!).Code);
        Assert.Equal(before, File.ReadAllBytes(mesh));
        Assert.Equal(["vase.json"], Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task RunsOnOneFile_NeverLeaveAnOlderOneThanTheySay()
    {
        string target = In("shared.json");
        for (int round = 0; round < 12; round++)
        {
            string name = $"round-{round}";
            string[] files =
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(i => Write($"in-{i}.json", Sheet("").Replace("\"version\"", $"\"name\": \"{name}\", \"version\""))),
            ];

            int[] codes = await Task.WhenAll(files.Select(file => Task.Run(() => Run("mesh", file, "--out-mesh", target).Code)));

            Assert.All(codes, code => Assert.Equal(0, code));
            Assert.Equal(name, PolygonMeshFile.Read(target).Mesh.Name);
        }
    }

    [Fact]
    public void AFailure_LeavesEveryFileAsItWas()
    {
        Directory.CreateDirectory(In("taken.fbx"));
        string old = Write("old.json", "as it was");

        (int code, JsonElement answer) = Run("mesh", Made("vase"), "--out-mesh", old, "--fbx", In("taken.fbx"));

        Assert.Equal(1, code);
        Assert.Contains("taken.fbx", Texts(answer.GetProperty("errors"))[0], StringComparison.Ordinal);
        Assert.Equal("as it was", File.ReadAllText(old));
        Assert.Equal(
            ["old.json", "taken.fbx", "vase.json"],
            Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName).Order()
        );
    }

    [Fact]
    public void TheHelp_NamesTheCommand()
    {
        using var output = new StringWriter();

        Assert.Equal(0, DlenderProgram.Run(["--help"], output, TextWriter.Null, CancellationToken.None));

        Assert.Contains("dlender mesh <mesh file>", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageOfTheMeshFile_ShowsFilesThatBuild()
    {
        using var output = new StringWriter();

        Assert.Equal(0, DlenderProgram.Run(["format", "mesh", "all"], output, TextWriter.Null, CancellationToken.None));
        string page = output.ToString().ReplaceLineEndings("\n");
        string[] examples =
        [
            .. page.Split("\n{").Skip(1).Select(rest => "{" + rest[..(rest.IndexOf("\n}", StringComparison.Ordinal) + 2)]),
        ];
        // The four before the last are built by ModelsDocumentationTests and TypedSetTests, which have the models for them.
        Assert.Equal(7, examples.Length);
        Assert.Equal(PolygonFormat.GuardExample.ReplaceLineEndings("\n"), examples[2]);
        Assert.Equal(PolygonFormat.TypedExample.ReplaceLineEndings("\n"), examples[3]);
        Assert.Equal(PolygonFormat.MovedExample.ReplaceLineEndings("\n"), examples[4]);
        Assert.Equal(PolygonFormat.RigExample.ReplaceLineEndings("\n"), examples[5]);
        Assert.Equal(PolygonFormat.NamedExample.ReplaceLineEndings("\n"), examples[6]);
        (int code, JsonElement answer) = Run("mesh", Write("gutter.json", examples[0]), "--fbx", In("gutter.fbx"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(8, answer.GetProperty("triangles").GetInt32());
        Assert.False(answer.TryGetProperty("notes", out _));

        Assert.Equal(In("chair.glb"), Path.GetFullPath(Chair("chair.glb")));
        (code, answer) = Run(
            "mesh",
            Write("chair.json", examples[1]),
            "--colour",
            In("new-colour.png"),
            "--picture",
            In("new.png")
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(0, answer.GetProperty("openEdges").GetInt32());
        Assert.True(File.Exists(In("new-colour.png")) && File.Exists(In("new-front.png")) && File.Exists(In("new-side.png")));

        (code, answer) = Run("mesh", Write("wedge.json", examples[6]), "--glb", In("wedge.glb"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal((8, 0, 0), (Whole("triangles"), Whole("openEdges"), Whole("inward")));

        int Whole(string key) => answer.GetProperty(key).GetInt32();
    }

    [Fact]
    public void ThePageOfTheMeshFile_IsShort_AndThoseNamedBehindItFollowInTheirOrder()
    {
        Assert.Equal(PolygonFormat.Overview, Page("format", "mesh"));
        Assert.Equal(PolygonFormat.PageOf("ground"), Page("format", "mesh", "ground"));
        Assert.Equal(
            PolygonFormat.PageOf("views") + Environment.NewLine + Environment.NewLine + PolygonFormat.PageOf("animate"),
            Page("format", "mesh", "views", "animate")
        );

        static string Page(params string[] args)
        {
            using var output = new StringWriter();
            Assert.Equal(0, DlenderProgram.Run(args, output, TextWriter.Null, CancellationToken.None));
            return output.ToString()[..^Environment.NewLine.Length];
        }
    }

    [Fact]
    public void AWrongPage_NamesTheOneOfTheMeshFile()
    {
        (int code, JsonElement answer) = Run("format", "messh");

        Assert.Equal(2, code);
        Assert.Contains("'mesh'", Texts(answer.GetProperty("errors"))[0], StringComparison.Ordinal);
    }

    /// <summary>A chair of six rounded boxes, the seat red and the others blue, as a GLB; gives the name of the file.</summary>
    private string Chair(string name)
    {
        (Vector3 Low, Vector3 High)[] boxes =
        [
            (new(-0.25f, -0.25f, 0.42f), new(0.25f, 0.25f, 0.48f)),
            (new(-0.25f, 0.2f, 0.5f), new(0.25f, 0.25f, 1)),
            .. from x in new[] { -0.24f, 0.19f }
            from y in new[] { -0.24f, 0.19f }
            select (new Vector3(x, y, 0), new Vector3(x + 0.05f, y + 0.05f, 0.4f)),
        ];
        int[] faces = [0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5];
        var mesh = new PolygonMesh
        {
            Name = "chair",
            Points = boxes
                .SelectMany(box =>
                    Enumerable
                        .Range(0, 8)
                        .Select(i => new Vector3(
                            (i & 1) == 0 ? box.Low.X : box.High.X,
                            (i & 2) == 0 ? box.Low.Y : box.High.Y,
                            (i & 4) == 0 ? box.Low.Z : box.High.Z
                        ))
                )
                .ToArray(),
            Sizes = Enumerable.Repeat(4, boxes.Length * 6).ToArray(),
            Corners = Enumerable.Range(0, boxes.Length).SelectMany(box => faces.Select(corner => (box * 8) + corner)).ToArray(),
            Materials = [new PolygonMaterial("seat", Vector3.UnitX), new PolygonMaterial("wood", Vector3.UnitZ)],
            FaceMaterials = Enumerable.Range(0, boxes.Length * 6).Select(face => face < 6 ? 0 : 1).ToArray(),
        };
        using FileStream file = File.Create(In(name));
        GlbWriter.Write(new SoftenStep(2, []).Run(mesh).ToModel(), file);
        return file.Name;
    }

    [Fact]
    public void MomentsOfAClip_BecomeAPictureEach()
    {
        string file = Write(
            "moments.json",
            $$"""
            { {{Flag}}, "views": [
              { "name": "a", "size": 32, "clip": "wave", "moments": [0, 0.04, { "at": 0.02, "centre": [0, 0, 0], "across": 3 }] },
              { "name": "b", "size": 32 }] }
            """
        );

        (int code, JsonElement answer) = Run("mesh", file, "--picture", In("seen.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(
            ["picture.a-0", "picture.a-1", "picture.a-2", "picture.b"],
            answer.GetProperty("files").EnumerateObject().Select(one => one.Name)
        );
        Assert.All(["a-0", "a-1", "a-2", "b"], name => Assert.True(File.Exists(In($"seen-{name}.png"))));
        // The flag has moved.
        Assert.NotEqual(File.ReadAllBytes(In("seen-a-0.png")), File.ReadAllBytes(In("seen-a-1.png")));
        Assert.Equal(2, Run("mesh", file, "--picture", In("seen.png"), "--fbx", In("seen-A-1.png")).Code);

        string late = Write(
            "late.json",
            $"{{ {Flag}, \"views\": [{{ \"name\": \"a\", \"clip\": \"wave\", \"moments\": [1] }}] }}"
        );
        (code, answer) = Run("mesh", late, "--picture", In("late.png"));
        Assert.Equal(1, code);
        Assert.Contains("the clip 'wave' goes from 0 to 0.04", answer.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(In("late-a-0.png")));
    }

    /// <summary>The way of a finished model to a small one with pictures.</summary>
    private static string ChairSteps(string model, int triangles) =>
        $$"""
            { "version": 1, "model": "{{Path.GetFileName(model)}}", "steps": [
              { "do": "turn", "degrees": 90 }, { "do": "keep", "as": "source" }, { "do": "weld", "share": 0.0005, "bare": true },
              { "do": "mend" }, { "do": "turnOut" }, { "do": "reduce", "triangles": {{triangles}} }, { "do": "mend" }, { "do": "turnOut" },
              { "do": "unwrap", "size": 128 }, { "do": "bake", "from": "source", "size": 128, "margin": 2 }, { "do": "place", "height": 0.9 }] }
            """;

    /// <summary>A folded sheet of one metre with a colour layer and the steps given.</summary>
    private static string Sheet(string steps) =>
        $$"""
            { "version": 1, "points": [0,0,0, 1,0,0, 1,1,0.5, 0,1,0.5], "sizes": [4], "corners": [0,1,2,3],
              "materials": [{ "name": "green" }], "colours": [{ "name": "Col", "values": [1,1,1,1, 1,1,1,1, 1,1,1,1, 1,1,1,1] }],
              "steps": [{{steps}}] }
            """;

    private static (int Code, JsonElement Answer) Run(params string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private static string[] Texts(JsonElement list) => [.. list.EnumerateArray().Select(text => text.GetString()!)];

    private static Model ReadFbx(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return new FbxReader().Read(source, new ModelReadOptions());
    }

    private static Model ReadGlb(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return new GltfReader().Read(source, new ModelReadOptions());
    }

    private static PixelBuffer Open(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8, null);
    }

    private string In(string name) => Path.Combine(_folder, name);

    /// <summary>One of the mesh files beside this class, as a file of its own.</summary>
    private string Made(string name)
    {
        using Stream kept = typeof(DlenderMeshTests).Assembly.GetManifestResourceStream($"Darkraise.Tests.Dlender.{name}.json")!;
        using FileStream file = File.Create(In($"{name}.json"));
        kept.CopyTo(file);
        return file.Name;
    }

    private string Write(string name, string text)
    {
        File.WriteAllText(In(name), text);
        return In(name);
    }
}

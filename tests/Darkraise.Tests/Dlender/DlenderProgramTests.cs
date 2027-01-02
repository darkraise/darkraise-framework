using System.Text;
using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Comparing;
using Darkraise.Tests.Models.Rigging;

namespace Darkraise.Tests.Dlender;

/// <summary>The program run in process on a made-up figure: a body with a head, 2 m tall, a dot a hundredth of a metre.</summary>
public sealed class DlenderProgramTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData]
    [InlineData("lok")]
    [InlineData("look")]
    [InlineData("compare", "--views", "views.json")]
    [InlineData("compare", "model.glb")]
    [InlineData("compare", "model.glb", "--views")]
    [InlineData("compare", "model.glb", "--views", "views.json", "--over", "much")]
    [InlineData("compare", "model.glb", "--views", "views.json", "front=a.png")]
    [InlineData("look", "views.json", "--ovr", "3")]
    [InlineData("look", "views.json", "--zoom", "front:1,2,3")]
    [InlineData("look", "side@far=a.png")]
    [InlineData("build")]
    [InlineData("build", "")]
    [InlineData("look", " ")]
    [InlineData("look", "views.json", "--out", "")]
    [InlineData("look", "front= ")]
    [InlineData("compare", "", "--views", "views.json")]
    [InlineData("compare", "model.glb", "--views", "")]
    [InlineData("compare", "model.glb", "--views=")]
    [InlineData("compare", "model.glb", "--views", "views.json", "--part", "head", "--over", "95")]
    [InlineData("compare", "model.glb", "--views", "views.json", "--face", "front:1,2,3")]
    [InlineData("compare", "model.glb", "--views", "views.json", "--face", "front:-9,40,9,20")]
    [InlineData("compare", "model.glb", "--views", "views.json", "--zoom", "10,20,30,40")]
    [InlineData("build", "doll.json", "--strict=yes")]
    [InlineData("build", "front=a.png")]
    [InlineData("format", "lofd")]
    [InlineData("format", "loft", "tub")]
    [InlineData("format", "mesh", "animat")]
    [InlineData("format", "animate")]
    [InlineData("help", "bild")]
    public void Wrong_arguments_give_2_and_a_sentence(params string[] arguments)
    {
        (int code, JsonElement answer) = Run(arguments);

        Assert.Equal(2, code);
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.NotEqual("", answer.GetProperty("errors")[0].GetString());
    }

    [Fact]
    public void A_misspelt_option_is_answered_with_the_nearest()
    {
        (_, JsonElement answer) = Run("compare", "model.glb", "--view", "views.json");

        Assert.Contains("--views", answer.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Wrong_input_gives_1_and_names_the_place()
    {
        string views = WriteViews();
        string misspelt = Write(
            "misspelt.json",
            File.ReadAllText(views).Replace("\"centre\"", "\"center\"", StringComparison.Ordinal)
        );
        string noModel = Write("no-model.glb", "this is no model");
        string model = WriteModel(20);

        Assert.Contains("front.center", Refused("look", misspelt), StringComparison.Ordinal);
        Assert.Contains("missing.json", Refused("look", In("missing.json")), StringComparison.Ordinal);
        Assert.NotEqual("", Refused("compare", noModel, "--views", views));
        Assert.Contains("'head'", Refused("compare", model, "--views", views, "--part", "haed"), StringComparison.Ordinal);
        Assert.Contains("'front'", Refused("look", views, "--zoom", "frnt:0,0,10,10"), StringComparison.Ordinal);
        Assert.Contains(
            "'front'",
            Refused("compare", model, "--views", views, "--zoom", "frnt:0,0,9,9"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "'front'",
            Refused("compare", model, "--views", views, "--face", "frnt:0,0,9,9"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Compare_measures_a_model_that_fits()
    {
        (int code, JsonElement answer) = Run("compare", WriteModel(20), "--views", WriteViews(), "--out", In("out"));

        Assert.Equal(0, code);
        Assert.True(answer.GetProperty("ok").GetBoolean());
        Assert.StartsWith("2.", answer.GetProperty("dlender").GetString(), StringComparison.Ordinal);
        Assert.Equal(16, answer.GetProperty("viewsHash").GetString()!.Length);
        Assert.InRange(answer.GetProperty("mean").GetDouble(), 98, 100);
        Assert.InRange(answer.GetProperty("ceiling").GetDouble(), 98, 100);
        Assert.True(answer.GetProperty("seconds").GetDouble() >= 0);
        Assert.Equal(
            ["front", "left"],
            answer.GetProperty("views").EnumerateArray().Select(v => v.GetProperty("view").GetString())
        );
        JsonElement gates = answer.GetProperty("gates");
        Assert.Equal(0, gates.GetProperty("badEdges").GetProperty("is").GetInt32());
        Assert.Equal(24, gates.GetProperty("triangles").GetProperty("is").GetInt32());
        Assert.Equal(95, gates.GetProperty("outlineMean").GetProperty("over").GetDouble());
        string sheet = answer.GetProperty("files").GetProperty("sheet").GetString()!;
        Assert.True(File.Exists(sheet));
        Assert.StartsWith(In("out").Replace('\\', '/'), sheet, StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_measures_colours_and_face_of_a_model_of_one_mesh()
    {
        string views = WriteColouredViews();
        string[] with = ["--views", views, "--face", "front:-12,20,12,60", "--zoom", "front:60,20,100,60", "--out", In("out")];

        (_, JsonElement right) = Run(["compare", WriteColoured("right.glb"), .. with]);
        (_, JsonElement blind) = Run(["compare", WriteColoured("blind.glb", eyes: false), .. with]);
        (_, JsonElement wrong) = Run(["compare", WriteColoured("wrong.glb", isBodyGreen: true), .. with]);

        Assert.True(right.GetProperty("ok").GetBoolean(), right.ToString());
        // The box is 24 dots wide: too small to be sure of the eyes.
        Assert.Equal(["faceMarks", "motion"], right.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name));
        JsonElement gates = right.GetProperty("gates");
        Assert.Equal(8, gates.GetProperty("colours").GetProperty("most").GetDouble());
        Assert.Equal(25, gates.GetProperty("face").GetProperty("most").GetDouble());
        Assert.False(blind.GetProperty("gates").GetProperty("face").GetProperty("ok").GetBoolean(), blind.ToString());
        Assert.Contains("row ", blind.GetProperty("face").GetProperty("worst")[0].GetString(), StringComparison.Ordinal);
        Assert.False(wrong.GetProperty("ok").GetBoolean());
        Assert.Contains(
            "front, part figure#",
            wrong.GetProperty("colours").GetProperty("worst")[0].GetString(),
            StringComparison.Ordinal
        );
        foreach (string file in (string[])["sheet", "sheet.grey", "figure", "figure.grey", "zoom.front"])
            Assert.True(File.Exists(right.GetProperty("files").GetProperty(file).GetString()), file);
        Assert.True(right.GetProperty("steps").GetProperty("colours").GetDouble() >= 0);
    }

    [Fact]
    public void Compare_names_the_places_where_a_part_comes_through_another()
    {
        string pinned = WriteModel(20, figure => figure.Oval("pin", 5, -8, 150, 10, 4.1, 10));

        (_, JsonElement answer) = Run("compare", pinned, "--views", WriteViews(), "--out", In("out"));
        (_, JsonElement alone) = Run("compare", pinned, "--views", WriteViews(), "--part", "pin", "--out", In("alone"));

        // It is told beside "ok", without a bar.
        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        Assert.False(answer.GetProperty("gates").TryGetProperty("specks", out _));
        JsonElement specks = answer.GetProperty("specks");
        Assert.Equal(1, specks.GetProperty("count").GetInt32());
        string worst = Assert.Single(specks.GetProperty("worst").EnumerateArray()).GetString()!;
        Assert.StartsWith("pin through body: ", worst, StringComparison.Ordinal);
        Assert.Contains("dots² large, seen from turn 0", worst, StringComparison.Ordinal);
        Assert.Matches("at x (4\\.[5-9]|5|5\\.[0-4]), y -10[0-9.]*, row 1(49\\.[5-9]|50|50\\.[0-4])$", worst);
        Assert.False(alone.TryGetProperty("specks", out _));
        Assert.Contains("alone", alone.GetProperty("notMeasured").GetProperty("specks").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_names_the_parts_with_holes_for_which_it_cannot_tell_that()
    {
        // The body is the first part with a material, the pin the last.
        Model pinned = new MadeFigure(220)
            .Box("body", -20, 20, -10, 10, 60, 220)
            .Coloured(190, 40, 40)
            .Oval("pin", 5, -8, 150, 10, 4.1, 10)
            .Coloured(40, 40, 190)
            .Build();
        ModelMaterial cut = pinned.Materials[0] with
        {
            AlphaMode = Darkraise.Models.AlphaMode.Mask,
            BaseColorTexture = new TextureSlot(0, 0),
        };
        var laced = new Model
        {
            Nodes = pinned.Nodes,
            SceneRoots = pinned.SceneRoots,
            Meshes = pinned.Meshes,
            Materials = [cut, pinned.Materials[1]],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Images = [new ModelImage { MimeType = "image/png", Data = new DrawnPicture(2, 2).Png() }],
        };
        using (FileStream file = File.Create(In("laced.glb")))
            GlbWriter.Write(laced, file);

        (_, JsonElement answer) = Run("compare", In("laced.glb"), "--views", WriteViews(), "--out", In("out"));

        Assert.Equal(0, answer.GetProperty("specks").GetProperty("count").GetInt32());
        string why = answer.GetProperty("notMeasured").GetProperty("specks").GetString()!;
        Assert.Contains("body", why, StringComparison.Ordinal);
        Assert.DoesNotContain("pin", why, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_names_the_places_where_a_part_comes_through_another()
    {
        const string Pinned = """
            { "dlender": 1, "name": "pinned", "views": { "metresPerDot": 0.01, "groundRow": 200 }, "parts": [
              { "name": "body", "shape": "loft", "rows": { "10": [-30, 30, -30, 30], "200": [-30, 30, -30, 30] } },
              { "name": "pin", "shape": "tube", "columns": 8, "path": [[0, -10, 100, 3], [0, -31, 100, 0.6]] } ] }
            """;

        (int code, JsonElement answer) = Run("build", Write("pinned.json", Pinned), "--out", In("out"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(1, answer.GetProperty("specks").GetProperty("count").GetInt32());
        Assert.StartsWith(
            "pin through body: ",
            answer.GetProperty("specks").GetProperty("worst")[0].GetString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Build_refuses_a_picture_of_the_network()
    {
        const string Named = """
            { "dlender": 1, "parts": [ { "name": "a", "shape": "tube", "path": [[0, 0, 1, 1], [0, 0, 9, 1]] } ], "views": {
              "metresPerDot": 0.01, "groundRow": 200, "front": { "picture": "//server/share/front.png", "centre": 50 } } }
            """;

        (int code, JsonElement answer) = Run("build", Write("named.json", Named), "--out", In("out"));

        Assert.NotEqual(0, code);
        Assert.Contains("a file on this computer", answer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_not_measured_is_said_with_its_reason()
    {
        string coloured = WriteColoured("right.glb");
        string views = WriteColouredViews();

        (_, JsonElement noFace) = Run("compare", coloured, "--views", views, "--out", In("out"));
        (_, JsonElement grey) = Run("compare", WriteModel(20), "--views", WriteViews(), "--out", In("out"));
        (_, JsonElement doll) = Run("build", Write("doll.json", FigureFormat.Doll), "--out", In("doll"));

        Assert.True(noFace.GetProperty("gates").TryGetProperty("colours", out _));
        Assert.Contains("--face", noFace.GetProperty("notMeasured").GetProperty("face").GetString(), StringComparison.Ordinal);
        Assert.Equal(["face", "motion"], noFace.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name));
        Assert.Equal(["colours", "face", "motion"], grey.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name));
        Assert.False(grey.GetProperty("files").TryGetProperty("sheet.grey", out _));
        Assert.Equal(
            ["outlines", "colours", "face", "motion"],
            doll.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name)
        );
    }

    [Fact]
    public void Of_several_clips_the_one_that_is_measured_is_named()
    {
        string file = Write(
            "flag.json",
            """
            { "version": 1, "points": [0, 0, 0, 0.4, 0, 0, 0.4, 0, 2, 0, 0, 2], "sizes": [4], "corners": [0, 1, 2, 3], "materials": [{ "name": "a" }],
              "bones": [{ "name": "pole", "place": [0, 0, 0] }], "weights": { "bones": [0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0], "values": [1,0,0,0, 1,0,0,0, 1,0,0,0, 1,0,0,0] },
              "clips": [{ "name": "wave", "rate": 25, "frames": 2, "bones": { "pole": { "turns": [0, 0, 0, 1, 0, 0, 0.6, 0.8], "places": [0, 0, 0, 0, 0, 0] } } },
                        { "name": "bow", "rate": 25, "frames": 2, "bones": { "pole": { "turns": [0, 0, 0, 1, 0.6, 0, 0, 0.8], "places": [0, 0, 0, 0, 0, 0] } } }] }
            """
        );
        (int written, JsonElement made) = Run("mesh", file, "--glb", In("flag.glb"));
        Assert.True(written == 0, made.ToString());

        (_, JsonElement answer) = Run("compare", In("flag.glb"), "--views", WriteViews(), "--out", In("out"));

        string why = answer.GetProperty("notMeasured").GetProperty("otherClips").GetString()!;
        Assert.Contains("2 clips", why, StringComparison.Ordinal);
        Assert.Contains("'wave' alone", why, StringComparison.Ordinal);
    }

    [Fact]
    public void What_could_not_be_read_or_drawn_of_a_model_is_said()
    {
        const string Body = """
            v -0.2 0 0.1
            v 0.2 0 0.1
            v 0.2 2 0.1
            v -0.2 2 0.1
            vt 0 0
            usemtl coat
            f 1/1 2/1 3/1 4/1
            """;
        Write("coat.mtl", "newmtl coat\nmap_Kd coat.png\n");
        Write("coat.png", "\u0089PNG and nothing more");
        string noColours = Write("no-colours.obj", "mtllib lost.mtl\n" + Body);
        string noPicture = Write("no-picture.obj", "mtllib coat.mtl\n" + Body);
        string[] with = ["--views", WriteColouredViews(), "--out", In("out")];

        (_, JsonElement lost) = Run(["compare", noColours, .. with]);
        (_, JsonElement broken) = Run(["compare", noPicture, .. with]);

        Assert.Contains("lost.mtl", lost.GetProperty("notMeasured").GetProperty("model").GetString(), StringComparison.Ordinal);
        Assert.Contains("decoded", broken.GetProperty("notMeasured").GetProperty("model").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void One_part_alone_has_no_bar_for_colours_and_one_for_the_face_when_it_is_the_face()
    {
        string model = In("parts.glb");
        using (FileStream file = File.Create(model))
            GlbWriter.Write(Coloured().Build(), file);
        string[] with = ["--views", WriteColouredViews(), "--face", "front:-12,20,12,60", "--out", In("out")];

        (_, JsonElement head) = Run(["compare", model, .. with, "--part", "head"]);
        (_, JsonElement body) = Run(["compare", model, .. with, "--part", "body"]);

        Assert.False(head.GetProperty("gates").GetProperty("colours").TryGetProperty("most", out _));
        Assert.False(head.GetProperty("gates").GetProperty("face").GetProperty("ok").GetBoolean(), "it has no eyes");
        Assert.False(body.GetProperty("gates").TryGetProperty("face", out _));
        Assert.Contains("'body'", body.GetProperty("notMeasured").GetProperty("face").GetString(), StringComparison.Ordinal);
        Assert.True(body.GetProperty("ok").GetBoolean(), body.ToString());
    }

    [Fact]
    public void Compare_looks_at_the_clip_of_a_model_of_one_mesh()
    {
        string[] with = ["--views", WriteViews(), "--out", In("out")];

        (_, JsonElement through) = Run(["compare", WriteMoved("through.glb", MovedFigure.Still), .. with]);
        (_, JsonElement along) = Run(["compare", WriteMoved("along.glb", MovedFigure.Swinging, lift: 0.5), .. with]);
        (_, JsonElement alone) = Run(["compare", In("through.glb"), .. with, "--part", "figure"]);

        JsonElement poking = through.GetProperty("gates").GetProperty("pokingPercent");
        Assert.Equal((false, 0.1), (poking.GetProperty("ok").GetBoolean(), poking.GetProperty("most").GetDouble()));
        Assert.Matches(
            "^figure#[12] through figure#[12]: .* dots out at 0.50 s, at rest at x .*, y .*, row 1[0-9]{2}",
            through.GetProperty("motion").GetProperty("poking")[0].GetString()!
        );
        Assert.True(through.GetProperty("gates").GetProperty("tornEdges").GetProperty("ok").GetBoolean());
        Assert.True(through.GetProperty("steps").GetProperty("motion").GetDouble() >= 0);
        JsonElement ground = along.GetProperty("gates").GetProperty("groundGap");
        Assert.False(ground.GetProperty("ok").GetBoolean());
        Assert.Equal(0, along.GetProperty("gates").GetProperty("pokingPercent").GetProperty("is").GetDouble());
        Assert.Contains("alone", alone.GetProperty("notMeasured").GetProperty("motion").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_box_without_a_face_is_refused_in_words()
    {
        string refused = Refused(
            "compare",
            WriteColoured("right.glb"),
            "--views",
            WriteColouredViews(),
            "--face",
            "front:40,20,60,60"
        );

        Assert.Contains("--face", refused, StringComparison.Ordinal);
        Assert.DoesNotContain("Parameter", refused, StringComparison.Ordinal);
        Assert.Contains(
            "7 by 7 dots",
            Refused("compare", In("right.glb"), "--views", In("coloured.json"), "--face", "front:-3,40,4,47"),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_missed_gate_gives_0_and_says_so()
    {
        string views = WriteViews();
        string wide = WriteModel(28);

        (int code, JsonElement answer) = Run("compare", wide, "--views", views, "--out", In("out"));
        (_, JsonElement lower) = Run("compare", wide, "--views", views, "--out", In("out"), "--over", "50");

        Assert.Equal(0, code);
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.False(answer.GetProperty("gates").GetProperty("outlineMean").GetProperty("ok").GetBoolean());
        Assert.Contains(
            "too wide",
            answer.GetProperty("views")[0].GetProperty("faults")[0].GetString(),
            StringComparison.Ordinal
        );
        Assert.True(lower.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void An_open_edge_misses_its_gate_and_is_placed()
    {
        string model = WriteModel(
            20,
            figure => figure.Raw("leaf", [new(0, 0.5f, 0), new(0.05f, 0.5f, 0), new(0, 0.55f, 0)], [0, 1, 2])
        );

        (int code, JsonElement answer) = Run("compare", model, "--views", WriteViews(), "--out", In("out"));

        Assert.Equal(0, code);
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.Equal(3, answer.GetProperty("gates").GetProperty("badEdges").GetProperty("is").GetInt32());
        string fault = Assert.Single(answer.GetProperty("meshFaults").EnumerateArray()).GetString()!;
        Assert.StartsWith("leaf: 3 open edges", fault, StringComparison.Ordinal);
        Assert.Contains("row 1", fault, StringComparison.Ordinal);
    }

    [Fact]
    public void One_part_alone_has_no_outline_bar()
    {
        (_, JsonElement answer) = Run("compare", WriteModel(20), "--views", WriteViews(), "--part", "head", "--out", In("out"));

        Assert.True(answer.GetProperty("ok").GetBoolean());
        Assert.False(answer.GetProperty("gates").TryGetProperty("outlineMean", out _));
        Assert.Equal(12, answer.GetProperty("gates").GetProperty("triangles").GetProperty("is").GetInt32());
        Assert.True(answer.GetProperty("mean").GetDouble() < 50);
    }

    [Fact]
    public void Pictures_without_a_file_are_scaled_by_the_model()
    {
        WriteViews();

        (_, JsonElement answer) = Run(
            "compare",
            WriteModel(20),
            "front=" + In("front.png"),
            "left=" + In("left.png"),
            "--out",
            In("out")
        );

        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
    }

    [Fact]
    public void Look_tells_what_the_pictures_say_and_gives_a_block_to_paste()
    {
        WriteViews();

        (int code, JsonElement answer) = Run(
            "look",
            "front=" + In("front.png"),
            "side@90=" + In("left.png"),
            "--height",
            "2",
            "--rows",
            "50",
            "--zoom",
            "front:40,20,120,90",
            "--out",
            In("out")
        );

        Assert.Equal(0, code);
        JsonElement front = answer.GetProperty("pictures")[0];
        Assert.Equal("front", front.GetProperty("view").GetString());
        Assert.Equal([60, 20, 99, 219], front.GetProperty("box").EnumerateArray().Select(v => v.GetInt32()));
        Assert.Equal(-20, front.GetProperty("rows").GetProperty("150")[0][0].GetDouble());
        Assert.Equal(20, front.GetProperty("rows").GetProperty("150")[0][1].GetDouble());
        Assert.StartsWith("#3C3C3C", front.GetProperty("colours")[0].GetString(), StringComparison.Ordinal);
        Assert.Equal(0, answer.GetProperty("disagreements").GetArrayLength());
        string pasted = Write("pasted.json", "{ \"dlender\": 1, \"views\": " + answer.GetProperty("views").GetRawText() + " }");
        (_, JsonElement again) = Run("look", pasted, "--out", In("again"));
        Assert.Equal(answer.GetProperty("viewsHash").GetString(), again.GetProperty("viewsHash").GetString());

        JsonElement files = answer.GetProperty("files");
        using PixelBuffer cutout = Open(files.GetProperty("cutout.front").GetString()!);
        Assert.Equal((160, 240), (cutout.Width, cutout.Height));
        Assert.Equal(0, cutout.GetRow(0, 0)[3]);
        Assert.Equal(255, cutout.GetRow(0, 150)[(80 * 4) + 3]);
        using PixelBuffer zoom = Open(files.GetProperty("zoom.front").GetString()!);
        Assert.True(zoom.Width > 800);
    }

    [Fact]
    public void Look_without_out_leaves_the_folder_of_the_rounds_alone()
    {
        Assert.Equal("dlender-look", Path.GetFileName(OutputFiles.FolderOf(null, LookCommand.UsualFolder)));
        Assert.Equal("dlender-out", Path.GetFileName(OutputFiles.FolderOf(null)));
        Assert.Equal(In("mine"), OutputFiles.FolderOf(In("mine"), LookCommand.UsualFolder));
    }

    [Fact]
    public void Build_makes_the_doll_of_the_format_and_counts_the_rounds()
    {
        string doll = Write("doll.json", FigureFormat.Doll);

        (int code, JsonElement answer) = Run("build", doll, "--strict", "--out", In("out"));
        (_, JsonElement again) = Run("build", doll, "--out", In("out"));

        Assert.Equal(0, code);
        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        Assert.False(answer.TryGetProperty("mean", out _));
        JsonElement gates = answer.GetProperty("gates");
        Assert.Equal(
            ["badEdges", "triangles", "rawPercent", "partNumbers", "fileNumbers"],
            gates.EnumerateObject().Select(g => g.Name)
        );
        Assert.Equal(
            ["head", "body", "arm.L", "arm.R", "skirt"],
            answer.GetProperty("parts").EnumerateObject().Select(p => p.Name)
        );
        Assert.Equal(21, answer.GetProperty("parts").GetProperty("arm.R").GetProperty("numbers").GetInt32());
        Assert.StartsWith("the first", answer.GetProperty("round").GetProperty("verdict").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, again.GetProperty("round").GetProperty("tries").GetInt32());
        Assert.StartsWith(
            "as good as round 1",
            again.GetProperty("round").GetProperty("verdict").GetString(),
            StringComparison.Ordinal
        );
        foreach (string file in new[] { "doll.glb", "figure.png", "rounds.jsonl", "rounds/0002.json" })
            Assert.True(File.Exists(Path.Combine(In("out"), file)), file);
        Assert.Empty(Directory.GetFiles(In("out"), "*.new", SearchOption.AllDirectories));
    }

    /// <summary>The doll with a layer of paint on its head.</summary>
    private static string Painted(string layer) =>
        FigureFormat
            .Doll.Replace("\"dlender\": 1,", "\"dlender\": 1, \"paint\": { \"sheet\": 512 },", StringComparison.Ordinal)
            .Replace("\"name\": \"head\",", $"\"name\": \"head\", \"paint\": [{layer}],", StringComparison.Ordinal);

    [Fact]
    public void Strict_refuses_a_figure_with_its_picture_pasted_on()
    {
        string pasted = Painted(
            """
            { "kind": "picture", "picture": "pasted.png", "from": [-60, 10], "to": [60, 200], "edge": 0 },
            { "kind": "picture", "picture": "pasted.png", "turn": 180, "from": [-60, 10], "to": [60, 200], "edge": 0 }
            """
        );
        File.WriteAllBytes(In("pasted.png"), new DrawnPicture(120, 190).Box(0, 0, 120, 190).Png());

        (_, JsonElement answer) = Run("build", Write("pasted.json", pasted), "--strict", "--out", In("pasted"));

        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.False(answer.GetProperty("gates").GetProperty("copiedPercent").GetProperty("ok").GetBoolean());
        Assert.InRange(answer.GetProperty("paint").GetProperty("copiedPercent").GetDouble(), 8, 12);
        Assert.Equal(0, answer.GetProperty("paint").GetProperty("creasedPercent").GetDouble());
    }

    [Fact]
    public void Strict_tells_the_copied_share_of_one_part_alone_without_a_bar()
    {
        string copied = Write("copied.json", Painted("""{ "kind": "table", "colours": { "0": ["#E08070"] } }"""));

        (_, JsonElement answer) = Run("build", copied, "--only", "head", "--strict", "--out", In("out"));

        JsonElement gates = answer.GetProperty("gates");
        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        Assert.False(gates.GetProperty("copiedPercent").TryGetProperty("most", out _));
        Assert.InRange(gates.GetProperty("copiedPercent").GetProperty("is").GetDouble(), 40, 100);
        foreach (string held in new[] { "rawPercent", "partNumbers", "fileNumbers", "paintRigNumbers" })
            Assert.True(gates.GetProperty(held).TryGetProperty("most", out _), held);
    }

    [Fact]
    public void Strict_holds_the_copied_paint_and_its_numbers()
    {
        string many = string.Join(", ", Enumerable.Range(0, 501).Select(i => $"\"{i}\": 0.5"));
        string said = Painted("""{ "kind": "spot", "colour": "#E08070", "at": [9, -14, 53], "size": [5, 6, 4] }""");
        string copied = Painted("""{ "kind": "table", "colours": { "0": ["#E08070"] } }""");
        string typed = Painted($$"""{ "kind": "ramp", "colour": "#E08070", "rows": { {{many}} } }""");

        (_, JsonElement first) = Run("build", Write("said.json", said), "--strict", "--out", In("said"));
        (_, JsonElement second) = Run("build", Write("copied.json", copied), "--strict", "--out", In("copied"));
        (_, JsonElement third) = Run("build", Write("typed.json", typed), "--strict", "--out", In("typed"));

        Assert.True(first.GetProperty("ok").GetBoolean(), first.ToString());
        Assert.Equal(0, first.GetProperty("paint").GetProperty("copiedPercent").GetDouble());
        Assert.Equal(["copiedPercent"], Missed(second));
        Assert.InRange(second.GetProperty("gates").GetProperty("copiedPercent").GetProperty("is").GetDouble(), 10, 40);
        Assert.Equal(["paintRigNumbers"], Missed(third));
        Assert.Equal(1003, third.GetProperty("paint").GetProperty("numbers").GetInt32());

        static string[] Missed(JsonElement answer) =>
            [
                .. answer
                    .GetProperty("gates")
                    .EnumerateObject()
                    .Where(gate => !gate.Value.GetProperty("ok").GetBoolean())
                    .Select(gate => gate.Name),
            ];
    }

    [Fact]
    public void Build_rigs_a_figure_and_counts_its_numbers()
    {
        string rigged = FigureFormat
            .Doll.Replace(
                "\"dlender\": 1,",
                """
                "dlender": 1, "rig": { "spine": { "from": [0, 0, 120], "to": [0, 0, 70] },
                  "upper.L": { "from": [14, 0, 80], "to": [36, 0, 116], "parent": "spine" } },
                """,
                StringComparison.Ordinal
            )
            .Replace("\"shape\":", "\"bones\": \"spine\", \"shape\":", StringComparison.Ordinal);
        string blended = rigged.Replace(
            "\"bones\": \"spine\", \"shape\": \"tube\"",
            "\"bones\": [\"spine\", { \"to\": \"upper.L\" }], \"shape\": \"tube\"",
            StringComparison.Ordinal
        );
        string many = string.Join(", ", Enumerable.Range(0, 501).Select(i => $"\"{i}\": 0.5"));

        (_, JsonElement answer) = Run("build", Write("rigged.json", blended), "--strict", "--out", In("rigged"));
        (_, JsonElement typed) = Run(
            "build",
            Write(
                "typed.json",
                blended.Replace(
                    "\"to\": \"upper.L\"",
                    $$"""
                    "to": "upper.L", "rows": { {{many}} }
                    """,
                    StringComparison.Ordinal
                )
            ),
            "--strict",
            "--out",
            In("typed")
        );

        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        Assert.Equal(3, answer.GetProperty("rig").GetProperty("bones").GetInt32());
        Assert.Equal(12, answer.GetProperty("rig").GetProperty("numbers").GetInt32());
        Assert.Contains("no walk", answer.GetProperty("notMeasured").GetProperty("motion").GetString(), StringComparison.Ordinal);
        Assert.True(answer.GetProperty("steps").TryGetProperty("rig", out _));
        Assert.Equal(1014, typed.GetProperty("gates").GetProperty("paintRigNumbers").GetProperty("is").GetDouble());
        Assert.False(typed.GetProperty("ok").GetBoolean());
        Assert.StartsWith(
            "parts[0]: 'head' has no 'bones'",
            Refused(
                "build",
                Write(
                    "left.json",
                    rigged.Replace("\"bones\": \"spine\", \"shape\": \"loft\"", "\"shape\": \"loft\"", StringComparison.Ordinal)
                )
            ),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Build_lets_a_figure_walk_and_looks_at_it()
    {
        string doll = Write("doll.json", WalkingDoll.Text);

        (_, JsonElement answer) = Run("build", doll, "--strict", "--out", In("out"));
        (_, JsonElement part) = Run("build", doll, "--only", "body", "--out", In("out"));

        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        JsonElement gates = answer.GetProperty("gates");
        foreach (string gate in new[] { "tornEdges", "groundGap", "pokingPercent", "paintRigNumbers" })
            Assert.True(gates.GetProperty(gate).GetProperty("ok").GetBoolean(), gate);
        Assert.Equal(
            ["outlines", "colours", "face"],
            answer.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name)
        );
        Assert.True(answer.GetProperty("steps").TryGetProperty("walk", out _));
        using PixelBuffer moments = Open(answer.GetProperty("files").GetProperty("walk").GetString()!);
        Assert.True(moments.Width > moments.Height);
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(answer.GetProperty("files").GetProperty("model").GetString()!);
        Assert.Equal("walk", Assert.Single(model.Animations).Name);
        Assert.Contains("alone", part.GetProperty("notMeasured").GetProperty("motion").GetString(), StringComparison.Ordinal);
        Assert.False(part.GetProperty("files").TryGetProperty("walk", out _));
    }

    [Fact]
    public void Build_measures_against_the_pictures_its_file_names()
    {
        WriteViews();
        string parts = Write("parts.json", Parts(20));
        string wide = Write("wide.json", Parts(30));

        (_, JsonElement fits) = Run("build", parts, "--out", In("out"));
        (int code, JsonElement misses) = Run("build", wide, "--out", In("out"));
        (_, JsonElement part) = Run("build", wide, "--only", "head", "--zoom", "front:60,20,100,60", "--out", In("out"));

        Assert.True(fits.GetProperty("ok").GetBoolean(), fits.ToString());
        Assert.Equal(0, code);
        Assert.False(misses.GetProperty("ok").GetBoolean());
        Assert.StartsWith(
            "worse than round 1",
            misses.GetProperty("round").GetProperty("verdict").GetString(),
            StringComparison.Ordinal
        );
        Assert.Contains("body", misses.GetProperty("views")[0].GetProperty("faults")[0].GetString(), StringComparison.Ordinal);
        Assert.False(part.GetProperty("gates").TryGetProperty("outlineMean", out _));
        Assert.Equal(1, part.GetProperty("round").GetProperty("tries").GetInt32());
        Assert.EndsWith("figure.head.glb", part.GetProperty("files").GetProperty("model").GetString(), StringComparison.Ordinal);
        Assert.EndsWith(
            "zoom.front.head.png",
            part.GetProperty("files").GetProperty("zoom.front").GetString(),
            StringComparison.Ordinal
        );
        Assert.Contains("'head'", Refused("build", parts, "--only", "haed"), StringComparison.Ordinal);
    }

    [Fact]
    public void Build_paints_a_figure_and_measures_its_colours_and_face()
    {
        WriteColouredViews();
        string painted = Write("painted.json", ColouredParts("-12", "12"));
        string beside = Write("beside.json", ColouredParts("60", "70"));

        (_, JsonElement answer) = Run("build", painted, "--out", In("out"));

        Assert.True(answer.GetProperty("ok").GetBoolean(), answer.ToString());
        Assert.InRange(answer.GetProperty("gates").GetProperty("colours").GetProperty("is").GetDouble(), 0, 3);
        Assert.InRange(answer.GetProperty("gates").GetProperty("face").GetProperty("is").GetDouble(), 0, 10);
        Assert.Equal("front:-12,20,12,60", answer.GetProperty("face").GetProperty("box").GetString());
        Assert.Equal(["faceMarks", "motion"], answer.GetProperty("notMeasured").EnumerateObject().Select(one => one.Name));
        Assert.Equal(1024, answer.GetProperty("paint").GetProperty("sheet").GetInt32());
        Assert.True(File.Exists(Path.Combine(In("out"), "compare.grey.png")));
        Assert.StartsWith("paint.face: ", Refused("build", beside), StringComparison.Ordinal);
        Assert.StartsWith(
            "paint.face.view: ",
            Refused("build", Write("back.json", ColouredParts("-12", "12", "back"))),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_round_that_fails_leaves_the_last_one_whole()
    {
        string doll = Write("doll.json", FigureFormat.Doll);
        Run("build", doll, "--out", In("out"));
        Dictionary<string, byte[]> before = Files();

        string misspelt = Write(
            "doll.json",
            FigureFormat.Doll.Replace("\"steps\": 14", "\"stesp\": 14", StringComparison.Ordinal)
        );
        (int code, JsonElement wrong) = Run("build", misspelt, "--out", In("out"));
        Write("doll.json", FigureFormat.Doll);
        using var output = new StringWriter();
        int stopped = DlenderProgram.Run(
            ["build", doll, "--out", In("out")],
            output,
            TextWriter.Null,
            new CancellationToken(true)
        );

        Assert.Equal((1, 1), (code, stopped));
        Assert.StartsWith(
            "parts[0].stesp: this key is not known; the nearest is 'steps'",
            wrong.GetProperty("errors")[0].GetString(),
            StringComparison.Ordinal
        );
        Dictionary<string, byte[]> after = Files();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach ((string name, byte[] content) in before)
            Assert.Equal(content, after[name]);

        Dictionary<string, byte[]> Files() =>
            Directory.GetFiles(In("out"), "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
    }

    [Fact]
    public void A_model_that_is_a_mere_point_is_refused()
    {
        string path = In("point.obj");
        File.WriteAllText(path, "v 1 1 1\nv 1 1 1\nv 1 1 1\nf 1 2 3\n");

        Assert.Contains("point", Refused("compare", path, "--views", WriteViews()), StringComparison.Ordinal);
    }

    [Fact]
    public void Views_named_in_other_letters_get_files_of_their_own()
    {
        WriteViews();

        (int code, JsonElement answer) = Run(
            "look",
            "\u524d@0=" + In("front.png"),
            "\u5f8c@180=" + In("front.png"),
            "?@90=" + In("left.png"),
            "*@270=" + In("left.png"),
            "--out",
            In("out")
        );

        Assert.Equal(0, code);
        string[] files = [.. answer.GetProperty("files").EnumerateObject().Select(file => file.Value.GetString()!)];
        Assert.Equal(4, files.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(files, file => Assert.True(File.Exists(file), file));
    }

    [Theory]
    [InlineData("figure.png")]
    [InlineData("rounds.jsonl")]
    public void A_file_that_cannot_be_replaced_leaves_the_last_round_whole(string blocked)
    {
        string doll = Write("doll.json", FigureFormat.Doll);
        Run("build", doll, "--out", In("out"));
        byte[] model = File.ReadAllBytes(In("out/doll.glb"));
        File.Delete(In("out/" + blocked));
        Directory.CreateDirectory(In("out/" + blocked));
        Dictionary<string, byte[]> before = Files();
        Write("doll.json", FigureFormat.Doll.Replace("\"steps\": 14", "\"steps\": 16", StringComparison.Ordinal));

        (int code, JsonElement answer) = Run("build", doll, "--out", In("out"));

        Assert.Equal(1, code);
        Assert.NotEqual("", answer.GetProperty("errors")[0].GetString());
        Assert.Equal(model, File.ReadAllBytes(In("out/doll.glb")));
        Dictionary<string, byte[]> after = Files();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach ((string name, byte[] content) in before)
            Assert.Equal(content, after[name]);

        Dictionary<string, byte[]> Files() =>
            Directory.GetFiles(In("out"), "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
    }

    [Fact]
    public void Builds_side_by_side_are_all_counted()
    {
        string doll = Write("doll.json", FigureFormat.Doll);
        var numbers = new System.Collections.Concurrent.ConcurrentBag<int>();

        Parallel.ForEach(
            (string[])["head", "body", "arm.L", "skirt"],
            part =>
            {
                (int code, JsonElement answer) = Run("build", doll, "--only", part, "--out", In("out"));
                Assert.Equal(0, code);
                numbers.Add(answer.GetProperty("round").GetProperty("number").GetInt32());
            }
        );

        Assert.Equal([1, 2, 3, 4], numbers.Order());
        Assert.Equal(4, File.ReadAllLines(In("out/rounds.jsonl")).Length);
    }

    [Fact]
    public async Task Files_of_two_runs_go_into_a_folder_one_after_the_other()
    {
        using var first = new OutputFiles(In("out"));
        using var second = new OutputFiles(In("out"));
        first.Write("a", "a.txt", stream => stream.Write("first"u8));
        second.Write("a", "a.txt", stream => stream.Write("second"u8));
        first.Commit(CancellationToken.None);

        using var stop = new CancellationTokenSource(100);
        Assert.ThrowsAny<OperationCanceledException>(() => second.Commit(stop.Token));
        Assert.Equal("first", File.ReadAllText(In("out/a.txt")));
        Task waiting = Task.Run(() => second.Commit(CancellationToken.None));
        Assert.False(waiting.IsCompleted);
        first.Keep();
        await waiting.WaitAsync(TimeSpan.FromSeconds(20));
        second.Keep();

        Assert.Equal("second", File.ReadAllText(In("out/a.txt")));
    }

    [Fact]
    public void A_raw_guide_does_not_get_past_strict()
    {
        string points = string.Join(
            ", ",
            Enumerable.Range(0, 110).Select(i => $"[[-20, -9, {10 + i}], [0, -9.5, {10 + i}], [20, -9, {10 + i}]]")
        );
        string file = Write(
            "guide.json",
            $$"""
            { "dlender": 1, "views": { "metresPerDot": 0.01, "groundRow": 200 }, "parts": [
              { "name": "raw", "shape": "grid", "guide": true, "points": [{{points}}] },
              { "name": "sheet", "shape": "outlines", "columns": 9, "lines": [[[-8, 0, 20], [8, 0, 20]], [[-8, 0, 50], [8, 0, 50]]],
                "modifiers": [{ "kind": "lay", "on": "raw", "from": "front" }, { "kind": "thickness", "by": 1 }] } ] }
            """
        );

        (_, JsonElement answer) = Run("build", file, "--strict", "--out", In("out"));

        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.Equal(100, answer.GetProperty("gates").GetProperty("rawPercent").GetProperty("is").GetDouble());
        Assert.Equal(990, answer.GetProperty("gates").GetProperty("partNumbers").GetProperty("is").GetInt32());
    }

    [Fact]
    public void A_file_past_its_limit_is_refused_before_it_is_read()
    {
        string large = In("large.json");
        using (FileStream file = File.Create(large))
            file.SetLength(6_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Contains("6000000 bytes", Refused("build", large), StringComparison.Ordinal);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);
    }

    [Fact]
    public void A_picture_is_not_written_after_a_stop()
    {
        using var files = new OutputFiles(In("out"));
        using PixelBuffer picture = new DrawnPicture(50, 50).Open();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            files.WritePicture("a", "a.png", picture, new CancellationToken(true))
        );
    }

    [Fact]
    public void An_error_nobody_foresaw_goes_to_a_file_and_ends_with_minus_1()
    {
        int code = CrashFile.Guard(() => throw new InvalidOperationException("unforeseen"), In("crashes"));

        Assert.Equal(-1, code);
        string file = Assert.Single(Directory.GetFiles(In("crashes")));
        Assert.Contains("unforeseen", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal(3, CrashFile.Guard(() => 3, In("crashes")));
    }

    [Fact]
    public void Format_prints_the_overview_and_every_page()
    {
        using var output = new StringWriter();

        Assert.Equal(0, DlenderProgram.Run(["format"], output, TextWriter.Null, CancellationToken.None));
        foreach (string name in FigureFormat.Names)
            Assert.Equal(0, DlenderProgram.Run(["format", name], output, TextWriter.Null, CancellationToken.None));

        Assert.Contains(FigureFormat.Doll, output.ToString(), StringComparison.Ordinal);
        Assert.Contains("over 95 %", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("--over", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("colours by part at most 8 from the pictures'", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("face at most 25", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Format_prints_several_pages_of_both_files_and_none_twice()
    {
        Assert.Equal(Joined(FigureFormat.Page("loft"), FigureFormat.Page("hair")), Printed("format", "loft", "hair", "loft"));
        Assert.Equal(Joined(FigureFormat.Page("loft"), PolygonFormat.Overview), Printed("format", "loft", "mesh"));
        Assert.Equal(PolygonFormat.Page, Printed("format", "mesh", "ground", "all"));

        string both = Printed("format", "bones", "mesh", "bones", "ground", "bones");
        Assert.EndsWith(Joined(PolygonFormat.PageOf("bones"), PolygonFormat.PageOf("ground")), both, StringComparison.Ordinal);
        Assert.Contains(FigureFormat.Page("bones").Split('\n', 2)[1], both, StringComparison.Ordinal);

        static string Joined(params string[] pages) => string.Join(Environment.NewLine + Environment.NewLine, pages);
    }

    [Fact]
    public void A_page_that_both_files_have_tells_of_the_other()
    {
        string[] both = [.. FigureFormat.Names.Intersect(PolygonFormat.Names)];

        Assert.Equal(["bones", "named", "rig", "views"], both.Order(StringComparer.Ordinal));
        foreach (string name in both)
            Assert.Contains($"dlender format mesh {name}", Printed("format", name).Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("format mesh", Printed("format", "loft").Split('\n')[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_that_is_not_there_is_answered_with_the_way_to_the_nearest()
    {
        Assert.Contains("dlender format mesh animate ground", Error("format", "animate", "ground"), StringComparison.Ordinal);
        Assert.Contains("'animate'", Error("format", "mesh", "animat"), StringComparison.Ordinal);
        Assert.Contains("'loft'", Error("format", "mesh", "loft"), StringComparison.Ordinal);
        Assert.Contains("dlender format loft", Error("format", "mesh", "loft"), StringComparison.Ordinal);
        Assert.Contains("'build'", Error("help", "bild"), StringComparison.Ordinal);
    }

    [Fact]
    public void Help_is_no_mistake_and_leads_to_every_command()
    {
        string help = Printed("--help");

        Assert.Equal(help, Printed("help"));
        Assert.Equal(help, Printed("-h"));
        foreach (string word in new[] { "build", "mesh", "look", "compare", "format", "help answer", "format mesh" })
            Assert.Contains($"dlender {word} ", help, StringComparison.Ordinal);
        foreach (string topic in HelpText.Topics.Keys)
        {
            Assert.Equal(HelpText.Topics[topic], Printed("help", topic));
            if (topic != "answer")
                Assert.Equal(HelpText.Topics[topic], Printed(topic, "--help"));
        }

        Assert.Equal(HelpText.Topics["mesh"], Printed("mesh", "chair.json", "--help"));
        Assert.EndsWith(HelpText.Topics["answer"], Printed("help", "mesh", "answer"), StringComparison.Ordinal);
    }

    [Fact]
    public void Help_of_a_command_tells_all_there_is_to_know()
    {
        Assert.Contains("dlender-look", Printed("help", "look"), StringComparison.Ordinal);
        Assert.Contains("dlender format views", Printed("help", "compare"), StringComparison.Ordinal);
        string answer = Printed("help", "answer");
        foreach (string words in new[] { "\"specks\"", "\"poking\" is a fault", "\"sinking\" is none", "\"from\"", "\"inward\"" })
            Assert.Contains(words, answer, StringComparison.Ordinal);
        string build = Printed("help", "build");
        string numbers = build.Split("4000")[1].Split("1000")[0];
        Assert.Contains("views", numbers, StringComparison.Ordinal);
        string only = build.Split("--only <part>")[1].Split("--zoom")[0];
        foreach (string word in new[] { "outlines", "colours", "copied", "walk" })
            Assert.Contains(word, only, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_option_a_command_knows_stands_in_its_help()
    {
        foreach ((string name, Func<Arguments, TextWriter, CancellationToken, Answer> command) in DlenderProgram.Commands)
        {
            // An option that is not there is refused once the command has asked for all that are.
            Arguments arguments = Arguments.Parse(["--no-such-option=1"]);
            Assert.Throws<ArgumentsException>(() => command(arguments, TextWriter.Null, CancellationToken.None));

            Assert.NotEmpty(arguments.Known);
            string help = Printed("help", name);
            foreach (string option in arguments.Known.Append(Since.Option))
                Assert.Contains(option + " ", help, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void What_is_read_first_is_short()
    {
        Assert.True(Bytes(Printed("--help")) <= 3500, $"--help has {Bytes(Printed("--help"))} bytes");
        // What a clip needs, as the kick of 2026-12-29 did: 61,554 bytes before there were pages.
        int kick = new string[][]
        {
            ["--help"],
            ["format", "mesh"],
            ["format", "mesh", "typing", "animate", "ground", "check", "views"],
        }.Sum(call => Bytes(Printed(call)));
        Assert.True(kick <= 28_000, $"a clip needs {kick} bytes of help");

        static int Bytes(string text) => Encoding.UTF8.GetByteCount(text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_stopped_run_says_so()
    {
        using var output = new StringWriter();

        int code = DlenderProgram.Run(
            ["look", WriteViews(), "--out", In("out")],
            output,
            TextWriter.Null,
            new CancellationToken(true)
        );

        Assert.Equal(1, code);
        Assert.Contains("stopped", output.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")));
    }

    private static string Printed(params string[] arguments)
    {
        using var output = new StringWriter();
        Assert.Equal(0, DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None));
        return output.ToString()[..^Environment.NewLine.Length];
    }

    private static string Error(params string[] arguments)
    {
        (int code, JsonElement answer) = Run(arguments);
        Assert.Equal(2, code);
        return answer.GetProperty("errors")[0].GetString()!;
    }

    private string Refused(params string[] arguments)
    {
        (int code, JsonElement answer) = Run([.. arguments, "--out", In("refused")]);
        Assert.Equal(1, code);
        Assert.False(answer.GetProperty("ok").GetBoolean());
        return answer.GetProperty("errors")[0].GetString()!;
    }

    private static (int Code, JsonElement Answer) Run(params string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(arguments, output, TextWriter.Null, CancellationToken.None);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private string In(string name) => Path.Combine(_folder, name);

    private string Write(string name, string text)
    {
        File.WriteAllText(In(name), text);
        return In(name);
    }

    private string WriteModel(double halfWidth, Action<MadeFigure>? add = null)
    {
        MadeFigure figure = new MadeFigure(220)
            .Box("body", -halfWidth, halfWidth, -10, 10, 60, 220)
            .Box("head", -12, 12, -10, 10, 20, 60);
        add?.Invoke(figure);
        string path = In($"model{halfWidth}.glb");
        using FileStream file = File.Create(path);
        GlbWriter.Write(figure.Build(), file);
        return path;
    }

    /// <summary>A leg that swings in a tube, or takes it along, as a node of one mesh.</summary>
    private string WriteMoved(string name, int tube, double lift = 0)
    {
        using FileStream file = File.Create(In(name));
        MovedFigure figure = new MovedFigure { Swing = 15, Lift = lift }
            .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
            .Tube("tube", tube, 8, 9, 90, 160);
        GlbWriter.Write(figure.Build(("figure", [0, 1])), file);
        return In(name);
    }

    private static MadeFigure Coloured(bool eyes = true, bool isBodyGreen = false)
    {
        MadeFigure figure = new MadeFigure(220).Box("body", -20, 20, -10, 10, 60, 220);
        figure = isBodyGreen ? figure.Coloured(40, 180, 40) : figure.Coloured(190, 40, 40);
        figure = figure.Box("head", -12, 12, -10, 10, 20, 60).Coloured(230, 190, 160);
        return eyes
            ? figure
                .Box("eye.L", 3, 8, -11, -9, 34, 40)
                .Coloured(30, 30, 60)
                .Box("eye.R", -8, -3, -11, -9, 34, 40)
                .Coloured(30, 30, 60)
            : figure;
    }

    /// <summary>The coloured figure as a node of one mesh.</summary>
    private string WriteColoured(string name, bool eyes = true, bool isBodyGreen = false)
    {
        using FileStream file = File.Create(In(name));
        GlbWriter.Write(Coloured(eyes, isBodyGreen).BuildAsOne(), file);
        return In(name);
    }

    /// <summary>The colours are those the figure is drawn in: a strong red loses a little to its gloss.</summary>
    private string WriteColouredViews()
    {
        File.WriteAllBytes(
            In("coloured.png"),
            new DrawnPicture(160, 240)
                .Draw((x, y) => x is > 60 and < 100 && y is > 60 and < 220, (_, _) => (185, 56, 55, 255))
                .Draw((x, y) => x is > 68 and < 92 && y is > 20 and < 60, (_, _) => (230, 190, 160, 255))
                .Draw((x, y) => Math.Abs(x - 80) is > 3 and < 8 && y is > 34 and < 40, (_, _) => (30, 30, 60, 255))
                .Png()
        );
        return Write(
            "coloured.json",
            """
            { "metresPerDot": 0.01, "groundRow": 220, "distance": 8000, "front": { "picture": "coloured.png", "centre": 80 } }
            """
        );
    }

    /// <summary>The figure of <see cref="WriteModel"/> as parts, nearly boxes.</summary>
    private static string Parts(int halfWidth) =>
        $$"""
            { "dlender": 1, "views": "views.json", "parts": [
              { "name": "body", "shape": "loft", "round": 20, "columns": 48, "rows": {
                "60": [-{{halfWidth}}, {{halfWidth}}, -10, 10], "220": [-{{halfWidth}}, {{halfWidth}}, -10, 10] } },
              { "name": "head", "shape": "loft", "round": 20, "columns": 48, "rows": {
                "20": [-12, 12, -10, 10], "62": [-12, 12, -10, 10] } } ] }
            """;

    /// <summary>The figure of <see cref="Coloured"/> as painted parts, with its face between two columns.</summary>
    private static string ColouredParts(string left, string right, string view = "front") =>
        $$"""
            { "dlender": 1, "views": "coloured.json",
              "paint": { "sheet": 1024, "face": { "view": "{{view}}", "from": [{{left}}, 20], "to": [{{right}}, 60] } },
              "parts": [
              { "name": "body", "colour": "#BE2828", "shape": "loft", "round": 20, "columns": 48, "rows": {
                "60": [-20, 20, -10, 10], "220": [-20, 20, -10, 10] } },
              { "name": "head", "colour": "#E6BEA0", "shape": "loft", "round": 20, "columns": 48, "rows": {
                "20": [-12, 12, -10, 10], "62": [-12, 12, -10, 10] } },
              { "name": "eye.L", "colour": "#1E1E3C", "shape": "loft", "round": 20, "columns": 48, "rows": {
                "34": [3, 8, -11, -8], "40": [3, 8, -11, -8] }, "modifiers": [{ "kind": "mirror" }] } ] }
            """;

    private string WriteViews()
    {
        File.WriteAllBytes(In("front.png"), new DrawnPicture(160, 240).Box(60, 60, 100, 220).Box(68, 20, 92, 60).Png());
        File.WriteAllBytes(In("left.png"), new DrawnPicture(160, 240).Box(70, 20, 90, 220).Png());
        return Write(
            "views.json",
            """
            {
              "metresPerDot": 0.01, "groundRow": 220, "distance": 8000,
              "front": { "picture": "front.png", "centre": 80 },
              "left": { "picture": "left.png", "centre": 80 }
            }
            """
        );
    }

    private static PixelBuffer Open(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8, null);
    }
}

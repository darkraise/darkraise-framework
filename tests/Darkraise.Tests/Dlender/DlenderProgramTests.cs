using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models.Gltf;
using Darkraise.Tests.Models.Comparing;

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
    public void Help_is_no_mistake()
    {
        using var output = new StringWriter();

        Assert.Equal(0, DlenderProgram.Run(["--help"], output, CancellationToken.None));

        Assert.Contains("dlender look", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("dlender compare", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_stopped_run_says_so()
    {
        using var output = new StringWriter();

        int code = DlenderProgram.Run(["look", WriteViews(), "--out", In("out")], output, new CancellationToken(true));

        Assert.Equal(1, code);
        Assert.Contains("stopped", output.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")));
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
        int code = DlenderProgram.Run(arguments, output, CancellationToken.None);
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

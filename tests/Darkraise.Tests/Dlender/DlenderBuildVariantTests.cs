using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Dlender;

/// <summary><c>dlender build --variant</c> and <c>--seeds</c>, on a box that is held against a picture 40 columns wide.</summary>
public sealed class DlenderBuildVariantTests : IDisposable
{
    private const string Box = """
        { "dlender": 1, "name": "box", "views": "views.json", "named": { "wide": 20, "lean": "=any(-4, 4)", "tint": "#AA5533" },
          "parts": [{ "name": "body", "colour": "=tint", "shape": "loft", "round": 20, "columns": 48, "rows": {
            "60": ["=-wide", "=wide", -10, 10], "220": ["=-wide", "=wide", -10, 10] } }] }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-figures-").FullName;

    public DlenderBuildVariantTests()
    {
        File.WriteAllBytes(In("front.png"), new DrawnPicture(160, 240).Box(60, 60, 100, 220).Png());
        Write(
            "views.json",
            """
            { "metresPerDot": 0.01, "groundRow": 220, "distance": 8000, "front": { "picture": "front.png", "centre": 80 } }
            """
        );
        Write("box.json", Box);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Each_variant_is_a_folder_and_a_round_of_its_own_and_what_a_call_with_set_gives()
    {
        using var progress = new StringWriter { NewLine = "\n" };

        (int code, JsonElement answer) = Run(
            progress,
            ["--out", In("out"), "--set", "tint=#336699", "--variant", "fits:wide=20", "--variant", "broad:wide=30"]
        );

        Assert.True(code == 0, answer.ToString());
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.Matches("^1 of 2: fits, [0-9.]+ s\n2 of 2: broad, [0-9.]+ s\n$", progress.ToString());
        Assert.Equal(
            ["broad", "dlender.lock", "fits", "rounds", "rounds.jsonl", "variants.png"],
            Directory.GetFileSystemEntries(In("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        Assert.Equal("""{"1":"fits","2":"broad"}""", JsonSerializer.Serialize(answer.GetProperty("sheet")));
        Assert.EndsWith(
            "/out/variants.png",
            Assert.Single(answer.GetProperty("files").EnumerateObject()).Value.GetString(),
            StringComparison.Ordinal
        );
        Assert.True(answer.GetProperty("notMeasured").TryGetProperty("colours", out _));

        JsonElement[] variants = [.. answer.GetProperty("variants").EnumerateArray()];
        Assert.Equal(["fits", "broad"], variants.Select(one => one.GetProperty("name").GetString()));
        Assert.Equal([true, false], variants.Select(one => one.GetProperty("ok").GetBoolean()));
        Assert.Empty(variants[0].GetProperty("gates").EnumerateObject());
        JsonProperty missed = Assert.Single(variants[1].GetProperty("gates").EnumerateObject());
        Assert.Equal(("outlineMean", 95), (missed.Name, missed.Value.GetProperty("over").GetDouble()));
        Assert.Equal([1, 2], variants.Select(one => one.GetProperty("round").GetProperty("number").GetInt32()));
        Assert.StartsWith(
            "worse than round 1",
            variants[1].GetProperty("round").GetProperty("verdict").GetString(),
            StringComparison.Ordinal
        );

        string[] rounds = File.ReadAllLines(In("out/rounds.jsonl"));
        Assert.Equal(2, rounds.Length);
        Assert.Equal(
            """{"tint":"#336699","wide":"30"}""",
            JsonSerializer.Serialize(JsonElement.Parse(rounds[1]).GetProperty("set"))
        );
        Assert.Equal(Box, File.ReadAllText(In("out/rounds/0002.json")));

        foreach ((JsonElement variant, string wide) in variants.Zip(["wide=20", "wide=30"]))
        {
            string name = variant.GetProperty("name").GetString()!;
            (_, JsonElement alone) = Run(TextWriter.Null, ["--out", In("alone-" + name), "--set", "tint=#336699", "--set", wide]);
            Assert.Equal(
                alone.GetProperty("gates").GetProperty("triangles").GetProperty("is").GetInt32(),
                variant.GetProperty("triangles").GetInt32()
            );
            JsonProperty[] files = [.. variant.GetProperty("files").EnumerateObject()];
            Assert.Equal(alone.GetProperty("files").EnumerateObject().Select(one => one.Name), files.Select(one => one.Name));
            foreach (JsonProperty written in files)
            {
                string path = written.Value.GetString()!;
                Assert.Contains($"/out/{name}/", path, StringComparison.Ordinal);
                Assert.Equal(
                    File.ReadAllBytes(alone.GetProperty("files").GetProperty(written.Name).GetString()!),
                    File.ReadAllBytes(path)
                );
            }
        }
    }

    [Fact]
    public void One_that_fails_is_named_and_leaves_nothing_of_any()
    {
        (int code, JsonElement answer) = Run(
            TextWriter.Null,
            ["--out", In("out"), "--variant", "good:wide=20", "--variant", "bad:tint=red"]
        );

        Assert.Equal(1, code);
        Assert.StartsWith("variant bad: ", answer.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")));
    }

    [Fact]
    public void A_stop_between_two_leaves_nothing_and_counts_no_round()
    {
        Run(TextWriter.Null, ["--out", In("out")]);
        string[] before = [.. Directory.GetFileSystemEntries(In("out"), "*", SearchOption.AllDirectories).Order()];
        using var stop = new CancellationTokenSource();
        using var progress = new OnLine(() => stop.Cancel());

        (int code, JsonElement answer) = Run(
            progress,
            ["--out", In("out"), "--variant", "a:wide=20", "--variant", "b:wide=21"],
            stop.Token
        );

        Assert.Equal(1, code);
        Assert.Contains("stopped", answer.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
        Assert.Equal(before, Directory.GetFileSystemEntries(In("out"), "*", SearchOption.AllDirectories).Order());
        Assert.Single(File.ReadAllLines(In("out/rounds.jsonl")));
    }

    [Theory]
    [InlineData("rounds", "--variant", "rounds:wide=20")]
    [InlineData("Variants.png", "--variant", "Variants.png:wide=20")]
    [InlineData("16 at the most", "--seeds", "1-17")]
    [InlineData("the seed", "--seeds", "1-3")]
    public void What_cannot_be_made_is_refused_before_the_work(string part, params string[] typed)
    {
        // A draw that is nowhere used still hangs on the seed, so this one has none.
        Write("box.json", Box.Replace("\"=any(-4, 4)\"", "0", StringComparison.Ordinal));

        (int code, JsonElement answer) = Run(TextWriter.Null, ["--out", In("out"), .. typed]);

        Assert.Equal(2, code);
        Assert.Contains(part, answer.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(In("out")));
    }

    [Fact]
    public void One_that_stayed_as_it_was_and_misses_a_gate_is_told_again()
    {
        string[] call =
        [
            "--out",
            In("out"),
            "--variant",
            "fits:wide=20",
            "--variant",
            "broad:wide=30",
            "--since",
            In("last.json"),
        ];
        Run(TextWriter.Null, call);

        (int code, JsonElement answer) = Run(TextWriter.Null, call);

        Assert.True(code == 0, answer.ToString());
        Assert.True(answer.TryGetProperty("same", out _), answer.ToString());
        JsonElement[] variants = [.. answer.GetProperty("variants").EnumerateArray()];
        Assert.Equal(["name", "ok", "round"], variants[0].EnumerateObject().Select(one => one.Name));
        Assert.Equal(["name", "ok", "gates", "round"], variants[1].EnumerateObject().Select(one => one.Name));
        Assert.False(variants[1].GetProperty("gates").GetProperty("outlineMean").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Wide_figures_are_drawn_smaller_and_not_cut_off()
    {
        Model wide = new MadeFigure(220).Box("spear", -700, 700, -4, 4, 200, 210).Build();
        using var files = new OutputFiles(_folder);
        using var pictures = new VariantPictures(16);

        for (int i = 0; i < 16; i++)
            pictures.Add(wide, CancellationToken.None);
        pictures.Write(files, CancellationToken.None);
        files.Commit(CancellationToken.None);
        files.Keep();

        Assert.Equal("sheet", Assert.Single(files.Written).Key);
        using PixelBuffer sheet = Open(In("variants.png"));
        Assert.InRange(sheet.Width, 400, 1900);
        Assert.InRange(sheet.Height, 64, 1900);
    }

    [Fact]
    public void All_figures_have_one_scale()
    {
        using var files = new OutputFiles(_folder);
        using var pictures = new VariantPictures(2);

        // The second is as high and so wide that it alone would be drawn at half the scale.
        pictures.Add(
            new MadeFigure(220).Box("post", -20, 20, -20, 20, 20, 220).Coloured(190, 40, 40).Build(),
            CancellationToken.None
        );
        pictures.Add(
            new MadeFigure(220).Box("wall", -200, 200, -20, 20, 20, 220).Coloured(190, 40, 40).Build(),
            CancellationToken.None
        );
        pictures.Write(files, CancellationToken.None);
        files.Commit(CancellationToken.None);
        files.Keep();

        using PixelBuffer sheet = Open(In("variants.png"));
        int post = Rows(sheet, 0, sheet.Width / 8);
        int wall = Rows(sheet, sheet.Width / 2, sheet.Width);
        // At 45° the ends of the wall come nearer to the viewer, by a fortieth of the way.
        Assert.InRange(post, wall * 0.97, wall);
        Assert.True(wall > 100, $"{wall} rows");

        // The rows in which something red is seen.
        static int Rows(PixelBuffer sheet, int from, int to) =>
            Enumerable
                .Range(0, sheet.Height)
                .Count(y =>
                {
                    ReadOnlySpan<byte> row = sheet.GetRow(0, y);
                    int seen = 0;
                    for (int x = from; x < to; x++)
                        seen += row[x * 4] > row[(x * 4) + 1] + 40 ? 1 : 0;
                    return seen >= 4;
                });
    }

    private (int Code, JsonElement Answer) Run(TextWriter progress, string[] arguments, CancellationToken stop = default)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(["build", In("box.json"), .. arguments], output, progress, stop);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private static PixelBuffer Open(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8, null);
    }

    private string In(string name) => Path.Combine(_folder, name);

    private void Write(string name, string text) => File.WriteAllText(In(name), text);
}

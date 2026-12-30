using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Tests.Dlender;

/// <summary><c>dlender mesh --variant</c> and <c>--seeds</c>, on a flag whose height and checked clip have names.</summary>
public sealed class DlenderMeshVariantTests : IDisposable
{
    private const string Views = """
        { "name": "a", "size": 64, "clip": "wave", "moments": [0, 0.04] }, { "name": "top", "size": 32, "up": 90, "light": "flat" }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-variants-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Each_variant_is_what_a_call_with_set_gives()
    {
        string file = Flag("flag.json", Views);
        using var progress = new StringWriter { NewLine = "\n" };

        (int code, JsonElement answer) = Run(
            progress,
            [file, .. Outputs("all"), "--set", "of=still", "--variant", "tall:high=2", "--variant", "low:high=0.5,of=wave"]
        );

        Assert.True(code == 0, answer.ToString());
        Assert.False(answer.TryGetProperty("triangles", out _) || answer.TryGetProperty("files", out _));
        Assert.Matches("^1 of 2: tall, [0-9.]+ s\n2 of 2: low, [0-9.]+ s\n$", progress.ToString());
        JsonElement[] variants = [.. answer.GetProperty("variants").EnumerateArray()];
        Assert.Equal(["tall", "low"], variants.Select(one => one.GetProperty("name").GetString()));
        foreach (
            (JsonElement variant, string[] set, string size) in new[]
            {
                (variants[0], new[] { "--set", "high=2", "--set", "of=still" }, "[1,0,2]"),
                (variants[1], ["--set", "high=0.5"], "[1,0,0.5]"),
            }
        )
        {
            string name = variant.GetProperty("name").GetString()!;
            (_, JsonElement alone) = Run(TextWriter.Null, [file, .. Outputs("one"), .. set]);
            Assert.Equal(size, JsonSerializer.Serialize(variant.GetProperty("size")));
            foreach (string key in new[] { "triangles", "openEdges", "inward", "unweighted", "checks" })
                Assert.Equal(
                    JsonSerializer.Serialize(alone.GetProperty(key)),
                    JsonSerializer.Serialize(variant.GetProperty(key))
                );
            JsonProperty[] files = [.. variant.GetProperty("files").EnumerateObject()];
            Assert.Equal(alone.GetProperty("files").EnumerateObject().Select(one => one.Name), files.Select(one => one.Name));
            Assert.Equal(8, files.Length);
            foreach (JsonProperty written in files)
            {
                string path = written.Value.GetString()!;
                Assert.Matches($"^all(.clip)?-{name}[-@.]", Path.GetFileName(path));
                Assert.Equal(
                    File.ReadAllBytes(alone.GetProperty("files").GetProperty(written.Name).GetString()!),
                    File.ReadAllBytes(path)
                );
            }
        }

        Assert.True(File.Exists(In("all.clip-tall@wave.fbx")) && File.Exists(In("all-low-a-1.png")));
    }

    [Fact]
    public void One_sheet_shows_all_variants_and_all_their_views()
    {
        string file = Flag("flag.json", Views);

        (int code, JsonElement answer) = Run(
            TextWriter.Null,
            [file, "--sheet", In("all.png"), "--picture", In("one.png"), "--variant", "tall:high=2", "--variant", "low:high=0.5"]
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(
            """{"1":"tall: a-0 at 0 s","2":"tall: a-1 at 0.04 s","3":"tall: top","4":"low: a-0 at 0 s","5":"low: a-1 at 0.04 s","6":"low: top"}""",
            JsonSerializer.Serialize(answer.GetProperty("sheet"))
        );
        Assert.Equal("sheet", Assert.Single(answer.GetProperty("files").EnumerateObject()).Name);
        using PixelBuffer sheet = Open(In("all.png"));
        int left = 0;
        foreach (string name in new[] { "tall-a-0", "tall-a-1", "tall-top", "low-a-0", "low-a-1", "low-top" })
        {
            using PixelBuffer picture = Open(In($"one-{name}.png"));
            // Below the number each is as it is alone.
            for (int y = 20; y < picture.Height; y++)
                Assert.True(
                    picture
                        .GetRow(0, y)[..(picture.Width * 4)]
                        .SequenceEqual(sheet.GetRow(0, y).Slice(left * 4, picture.Width * 4)),
                    $"{name}, row {y}"
                );
            left += picture.Width + 4;
        }

        Assert.Equal(left - 4, sheet.Width);
    }

    [Fact]
    public void Without_views_a_variant_is_one_picture_called_by_its_name()
    {
        (int code, JsonElement answer) = Run(
            TextWriter.Null,
            [Flag("flag.json", ""), "--sheet", In("all.png"), "--seeds", "3-4"]
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal("""{"1":"seed3","2":"seed4"}""", JsonSerializer.Serialize(answer.GetProperty("sheet")));
    }

    [Fact]
    public void Each_seed_draws_anew_and_a_file_that_uses_none_is_refused()
    {
        string file = Flag("flag.json", "");

        (int code, JsonElement answer) = Run(
            TextWriter.Null,
            [file, "--out-mesh", In("m.json"), "--set", "spread=1", "--seeds", "1-3"]
        );

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(3, Enumerable.Range(1, 3).Select(seed => File.ReadAllText(In($"m-seed{seed}.json"))).Distinct().Count());

        File.WriteAllText(In("plain.json"), $"{{ {DlenderMeshTests.Flag} }}");
        Assert.Contains("the seed", Error(2, TextWriter.Null, In("plain.json"), "--seeds", "1-3"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("high=none", 1, 0)]
    [InlineData("hihg=1", 1, 0)]
    // No file can be named after this clip, which only the steps tell.
    [InlineData("last=a?b", 2, 1)]
    public void One_that_fails_is_named_and_leaves_nothing_of_any(string wrong, int expected, int done)
    {
        string file = Flag("flag.json", Views);
        File.WriteAllText(In("all-good.glb"), "from before");
        using var progress = new StringWriter { NewLine = "\n" };

        string error = Error(
            expected,
            progress,
            [file, .. Outputs("all"), "--sheet", In("deep/s.png"), "--variant", "good:high=1", "--variant", $"bad:{wrong}"]
        );

        Assert.StartsWith("variant bad: ", error, StringComparison.Ordinal);
        // What is wrong in a file is found before the first is made.
        Assert.Equal(done, progress.ToString().Count(sign => sign == '\n'));
        AssertNothingWritten();
    }

    [Fact]
    public void A_stop_between_two_leaves_nothing()
    {
        string file = Flag("flag.json", Views);
        File.WriteAllText(In("all-good.glb"), "from before");
        using var stop = new CancellationTokenSource();
        using var progress = new OnLine(stop.Cancel);

        (int code, JsonElement answer) = Run(
            progress,
            [file, .. Outputs("all"), "--variant", "good:high=1", "--variant", "next:high=2"],
            stop.Token
        );

        Assert.Equal(1, code);
        Assert.Contains("stopped", answer.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);
        AssertNothingWritten();
    }

    [Fact]
    public void A_file_that_changes_meanwhile_is_not_mixed_with_what_it_was()
    {
        string file = Flag("flag.json", Views);
        File.WriteAllText(In("all-good.glb"), "from before");
        using var progress = new OnLine(() => File.AppendAllText(file, " "));

        string error = Error(1, progress, [file, .. Outputs("all"), "--variant", "good:high=1", "--variant", "next:high=2"]);

        Assert.Contains("changed", error, StringComparison.Ordinal);
        AssertNothingWritten();
    }

    [Fact]
    public void Files_of_variants_that_would_meet_another_are_refused()
    {
        string file = Flag("flag-tall.json", """{ "name": "b-c", "size": 32 }, { "name": "c", "size": 32 }""");
        byte[] before = File.ReadAllBytes(file);

        string itself = Error(2, TextWriter.Null, file, "--out-mesh", In("flag.json"), "--variant", "tall:high=2");
        string twice = Error(
            2,
            TextWriter.Null,
            [file, "--picture", In("p.png"), "--variant", "x:high=1", "--variant", "x-b:high=2"]
        );

        Assert.Contains("the mesh file", itself, StringComparison.Ordinal);
        Assert.Contains("p-x-b-c.png", twice, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Equal(["flag-tall.json"], Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void More_than_64_are_refused() =>
        Assert.Contains(
            "64 at the most",
            Error(2, TextWriter.Null, Flag("flag.json", ""), "--seeds", "1-65"),
            StringComparison.Ordinal
        );

    private string[] Outputs(string name) =>
        [
            "--out-mesh",
            In($"{name}.json"),
            "--fbx",
            In($"{name}.fbx"),
            "--glb",
            In($"{name}.glb"),
            "--clips",
            In($"{name}.clip.fbx"),
            "--picture",
            In($"{name}.png"),
        ];

    private void AssertNothingWritten()
    {
        Assert.Equal(
            ["all-good.glb", "flag.json"],
            Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        Assert.Equal("from before", File.ReadAllText(In("all-good.glb")));
    }

    private static string Error(int expected, TextWriter progress, params string[] arguments)
    {
        (int code, JsonElement answer) = Run(progress, arguments);
        Assert.True(expected == code, $"{code}: {answer}");
        return answer.GetProperty("errors")[0].GetString()!;
    }

    private static (int Code, JsonElement Answer) Run(TextWriter progress, string[] arguments, CancellationToken stop = default)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(["mesh", .. arguments], output, progress, stop);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private static PixelBuffer Open(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8, null);
    }

    private string Flag(string name, string views)
    {
        const string Top = "1, 0, 1, 0, 0, 1], \"sizes\"";
        Assert.Contains(Top, DlenderMeshTests.Flag, StringComparison.Ordinal);
        string flag = DlenderMeshTests
            .Flag.Replace(Top, "\"=1+lean\", 0, \"=high\", \"=lean\", 0, \"=high\"], \"sizes\"", StringComparison.Ordinal)
            .Replace("\"still\"", "\"=last\"", StringComparison.Ordinal);
        File.WriteAllText(
            In(name),
            $$"""
            { "named": { "high": 1, "of": "wave", "last": "still", "spread": 0, "draw": "=any(-0.1, 0.1)", "lean": "=draw*spread" }, {{flag}}, "views": [{{views}}],
              "steps": [{ "do": "check", "clip": "=of" }] }
            """
        );
        return In(name);
    }

    private string In(string name) => Path.Combine(_folder, name);
}

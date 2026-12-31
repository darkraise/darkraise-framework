using System.Text.Json;
using Darkraise.Dlender;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Tests.Dlender;

/// <summary><c>dlender mesh --sheet</c>, on a flag whose clip lifts its cloth.</summary>
public sealed class DlenderMeshSheetTests : IDisposable
{
    // The views that show the clip stand round one that does not, so the order of the file is not that of the work.
    private const string Views = """
        { "name": "a", "size": 64, "clip": "wave", "moments": [0, 0.04] },
        { "name": "top", "size": 32, "up": 90, "light": "flat" },
        { "name": "b", "size": 48, "turn": 90, "clip": "wave", "moments": [{ "at": 0.02, "centre": [0, 0, 0], "across": 3 }] }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-sheet-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ASheet_ShowsEveryViewAndMoment_InTheOrderOfTheFile()
    {
        string file = Flag("flag.json", Views);

        (int code, JsonElement answer) = Run(file, "--sheet", In("deep/all.png"), "--picture", In("one.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(
            """{"1":"a-0 at 0 s","2":"a-1 at 0.04 s","3":"top","4":"b-0 at 0.02 s"}""",
            JsonSerializer.Serialize(answer.GetProperty("sheet"))
        );
        Assert.Equal(
            ["picture.a-0", "picture.a-1", "picture.b-0", "picture.top", "sheet"],
            FilesOf(answer).Order(StringComparer.Ordinal)
        );
        using PixelBuffer sheet = Open(In("deep/all.png"));
        Assert.Equal((64 + 4 + 64 + 4 + 32 + 4 + 48, 64), (sheet.Width, sheet.Height));
        int left = 0;
        foreach (string name in new[] { "a-0", "a-1", "top", "b-0" })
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
    }

    [Fact]
    public void ASheet_StandsAlone_AndIsTheSameOne()
    {
        string file = Flag("flag.json", Views);
        Run(file, "--sheet", In("beside.png"), "--picture", In("one.png"));
        File.Delete(In("one-a-0.png"));

        (int code, JsonElement answer) = Run(file, "--sheet", In("alone.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(["sheet"], FilesOf(answer));
        Assert.False(File.Exists(In("one-a-0.png")));
        Assert.Equal(File.ReadAllBytes(In("beside.png")), File.ReadAllBytes(In("alone.png")));
        (_, JsonElement without) = Run(file);
        Assert.False(without.TryGetProperty("sheet", out _));
    }

    [Fact]
    public void WithoutViews_TheSheetHasTheUsualPicture()
    {
        string file = Flag("flag.json", "");

        (int code, JsonElement answer) = Run(file, "--sheet", In("all.png"), "--picture", In("one.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal("""{"1":"picture"}""", JsonSerializer.Serialize(answer.GetProperty("sheet")));
        using PixelBuffer sheet = Open(In("all.png"));
        using PixelBuffer picture = Open(In("one.png"));
        Assert.Equal((picture.Width, picture.Height), (sheet.Width, sheet.Height));
        Assert.True(picture.GetRow(0, 320).SequenceEqual(sheet.GetRow(0, 320)));
    }

    [Fact]
    public void WhatDoesNotFit_GoesOnASecondSheet_WhichMeetsNoOtherFile()
    {
        string file = Flag(
            "flag.json",
            """
            { "name": "a", "size": 1000, "light": "flat" }, { "name": "b", "size": 1000, "light": "flat" }
            """
        );

        (int code, JsonElement answer) = Run(file, "--sheet", In("all.png"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal(["sheet", "sheet.2"], FilesOf(answer));
        Assert.EndsWith("/all-2.png", answer.GetProperty("files").GetProperty("sheet.2").GetString(), StringComparison.Ordinal);
        Assert.Equal(["1", "2"], answer.GetProperty("sheet").EnumerateObject().Select(one => one.Name));
        using PixelBuffer second = Open(In("all-2.png"));
        Assert.Equal((1000, 1000), (second.Width, second.Height));

        byte[] before = File.ReadAllBytes(In("all-2.png"));
        Assert.Equal(2, Run(file, "--sheet", In("all.png"), "--glb", In("ALL-2.png")).Code);
        File.Copy(file, In("all-2.json"));
        Assert.Equal(2, Run(In("all-2.json"), "--sheet", In("all.json")).Code);
        Assert.Equal(before, File.ReadAllBytes(In("all-2.png")));
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(In("all-2.json")));
    }

    [Fact]
    public void AViewLargerThanASheet_IsRefusedWithTheSizeThatFits_BeforeTheWork()
    {
        string file = Flag("flag.json", """{ "name": "small" }, { "name": "large", "size": 1901 }""");

        (int code, JsonElement answer) = Run(file, "--sheet", In("all.png"), "--glb", In("flag.glb"));

        Assert.Equal(2, code);
        string error = answer.GetProperty("errors")[0].GetString()!;
        Assert.Contains("'large' has a \"size\" of 1901", error, StringComparison.Ordinal);
        Assert.Contains("1900", error, StringComparison.Ordinal);
        Assert.Equal(["flag.json"], Directory.GetFileSystemEntries(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void Since_TellsOfTheSheetOnlyWhatIsNew()
    {
        string first = Flag("one.json", """{ "name": "a", "size": 32 }, { "name": "b", "size": 32 }""");
        string second = Flag("two.json", """{ "name": "a", "size": 32 }, { "name": "c", "size": 32 }""");
        Run(first, "--sheet", In("all.png"), "--since", In("last.json"));

        (int code, JsonElement answer) = Run(second, "--sheet", In("all.png"), "--since", In("last.json"));

        Assert.True(code == 0, answer.ToString());
        Assert.Equal("""{"2":"c"}""", JsonSerializer.Serialize(answer.GetProperty("sheet")));
    }

    private static IEnumerable<string> FilesOf(JsonElement answer) =>
        answer.GetProperty("files").EnumerateObject().Select(one => one.Name);

    private static (int Code, JsonElement Answer) Run(params string[] arguments)
    {
        using var output = new StringWriter();
        int code = DlenderProgram.Run(["mesh", .. arguments], output, TextWriter.Null, CancellationToken.None);
        return (code, JsonElement.Parse(output.ToString()));
    }

    private static PixelBuffer Open(string path)
    {
        using IByteSource source = ByteSource.FromFile(path);
        return CodecRegistry.CreateDefault().DecodeToBuffer(source, 0, DecodeLimits.Default, PixelFormat.Rgba8, null);
    }

    private string Flag(string name, string views)
    {
        File.WriteAllText(In(name), $"{{ {DlenderMeshTests.Flag}, \"views\": [{views}] }}");
        return In(name);
    }

    private string In(string name) => Path.Combine(_folder, name);
}

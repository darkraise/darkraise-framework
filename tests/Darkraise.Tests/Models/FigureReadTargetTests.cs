using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Models;

public sealed class FigureReadTargetTests
{
    private const string Box =
        """{ "name": "box", "shape": "loft", "rows": { "8": [-10, 10, -10, 10], "60": [-10, 10, -10, 10] } }""";

    private static FuzzTarget Target => FuzzTargets.Find("figure-read")!;

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        string[] modules = ["Building", "Comparing", "Painting", "Rigging"];
        Assert.Equal(modules.Select(module => $"Darkraise.Models.{module}"), Target.InstrumentPrefixes);
        Assert.Equal("figure-read.dict", Target.Dictionary);
        Assert.False(Target.SelfTest);
        Assert.All(modules, module => Assert.Contains($"src/Darkraise/Models/{module}", Target.SourcePaths));
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/FigureReadTarget.cs", Target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/figure-read/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(StringComparer.Ordinal),
        ];

    // The peak-* seeds are costly inputs within the target's limits: sheets laid on a skin, hundreds of pieces in one melt,
    // pictures laid on a figure, lines of hundreds of points, and a walk of rings of bones. The limits allow costlier ones,
    // but instrumented code is over ten times slower, and a seed that then takes libFuzzer's 10 s fails the campaign.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_within_the_budgets(string name)
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path($"fuzz/figure-read/seeds/{name}")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    // The target swallows refusals, so a seed the limits refuse would pass without reaching what it is there for.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_but_the_wrong_ones_is_a_figure_within_the_limits(string name)
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path($"fuzz/figure-read/seeds/{name}"));
        int end = Array.IndexOf(file, (byte)0);
        ReadOnlyMemory<byte> json = end < 0 ? file : file.AsMemory(0, end);
        byte[] picture = SeenPicture();
        Exception? error = Record.Exception(() => Make(json, picture));

        switch (name)
        {
            case "too-much.json":
                Assert.IsType<ModelLimitExceededException>(error);
                break;
            case "misspelt.json" or "views-alone.json":
                Assert.IsType<MalformedFileException>(error);
                break;
            case "views-file.json":
                Assert.IsType<FileNotFoundException>(Assert.IsType<MalformedFileException>(error).InnerException);
                break;
            default:
                Assert.Null(error);
                break;
        }
    }

    [Fact]
    public void The_seed_of_pins_through_a_body_has_places_to_find()
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path("fuzz/figure-read/seeds/through.json"));
        Model figure = FigureBuilder.Build(FigureFile.Read(file, _ => throw new FileNotFoundException())).Model;

        IReadOnlyList<PartSpeck> places = PartSpecks.Find(figure, FigureReadTarget.SpecksHeight).All;

        Assert.Equal(["pin.L", "pin.R"], places.Select(place => place.Part).Distinct().Order());
        Assert.All(places, place => Assert.Equal("body", place.Around));
    }

    [Fact]
    public void Of_a_figure_much_wider_than_high_the_target_finds_places_too()
    {
        // Two metres high and six wide.
        const string Wide = """
            { "dlender": 1, "views": { "metresPerDot": 0.01, "groundRow": 200 }, "parts": [
              { "name": "body", "shape": "loft", "rows": { "0": [-300, 300, -40, 40], "200": [-300, 300, -40, 40] } },
              { "name": "pin", "shape": "tube", "path": [[0, -20, 100, 4], [0, -40.9, 100, 0.6]] } ] }
            """;
        Model figure = FigureBuilder
            .Build(FigureFile.Read(Encoding.UTF8.GetBytes(Wide), _ => throw new FileNotFoundException()))
            .Model;

        Assert.Contains(PartSpecks.Find(figure, FigureReadTarget.SpecksHeight).All, place => place.Part == "pin");
    }

    private static void Make(ReadOnlyMemory<byte> json, byte[] picture)
    {
        FigureFile file = FigureFile.Read(json, Open, FigureReadTarget.Limits);
        BuiltFigure figure = FigureBuilder.Build(file);
        if (file.IsPainted)
            figure = FigurePainter.Paint(file, figure);
        if (file.IsRigged)
            figure = FigureRig.Bind(file, figure);
        if (file.IsWalking)
            _ = WalkClip.Make(file, figure);

        IByteSource Open(string path) =>
            path.EndsWith(".json", StringComparison.Ordinal)
                ? throw new FileNotFoundException(path)
                : ByteSource.FromMemory(picture);
    }

    [Theory]
    [InlineData("""{ "groundRow": 60, "front": { "picture": "p", "centre": 24 } }""", "is refused")]
    [InlineData("""{ "metresPerDot": 0.02, "groundRow": 60, "front": { "picture": "p", "centre": 24 } }""", "reads back as")]
    public void A_set_whose_own_text_is_refused_or_another_set_is_a_finding(string text, string says)
    {
        byte[] picture = SeenPicture();

        var error = Assert.Throws<InvalidOperationException>(() =>
            FigureReadTarget.HoldOwnText(
                text,
                "0123",
                _ => ByteSource.FromMemory(picture),
                FigureReadTarget.Limits.References,
                CancellationToken.None
            )
        );

        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    /// <summary>A picture of 48 by 64 pixels, clear but for a box.</summary>
    private static byte[] SeenPicture()
    {
        using PixelBuffer picture = PixelBuffer.Allocate(
            FigureReadTarget.PictureWidth,
            FigureReadTarget.PictureHeight,
            PixelFormat.Rgba8
        );
        for (int y = 0; y < picture.Height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            row.Clear();
            if (y is >= 8 and < 60)
                row[(14 * 4)..(34 * 4)].Fill(255);
        }

        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], output, new EncoderOptions());
        return output.ToArray();
    }

    [Fact]
    public void Broken_text_passes()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate([0xFF, 0x7B, 0xC0, 0x80, 0x7D]).Kind);
        // Found by the target on 2026-12-26: a key that is no text ended in an InvalidOperationException.
        Assert.Equal(FuzzKind.Pass, Evaluate("""{ "\ud800": 1, "dlender": 1 }"""u8.ToArray()).Kind);
    }

    [Fact]
    public void The_rectangles_behind_the_zero_change_the_picture_that_is_compared()
    {
        byte[] file = Encoding.ASCII.GetBytes(
            $$"""
            { "dlender": 1, "views": { "metresPerDot": 0.01, "groundRow": 60, "front": { "picture": "p", "centre": 24 } },
              "parts": [ {{Box}} ] }
            """
        );
        // The whole picture in one colour holds no figure, which refuses both readings before anything is drawn.
        byte[] empty = [.. file, 0, 0, 0, 255, 255, 90, 90, 90];

        Assert.True(Evaluate(file).BufferBytes > Evaluate(empty).BufferBytes);
    }

    // The costliest view to draw: the viewer looks as far from the picture as the target lets it, and the figure sticks
    // out by more than a picture on every side.
    [Theory]
    [InlineData(256, true)]
    [InlineData(-256, true)]
    [InlineData(257, false)]
    public void The_farthest_look_is_drawn_within_the_budgets(int far, bool drawn)
    {
        string views = string.Join(
            ", ",
            Enumerable.Range(0, 6).Select(i => $$""" "v{{i}}": { "picture": "p", "centre": {{far}}, "turn": {{i * 60}} } """)
        );
        FuzzVerdict verdict = Evaluate(
            Encoding.ASCII.GetBytes(
                $$"""
                { "dlender": 1, "views": { "metresPerDot": 0.01, "groundRow": 60, "eyeRow": {{far}}, {{views}} },
                  "parts": [ { "name": "box", "shape": "loft",
                    "rows": { "-900": [-900, 900, -900, 900], "900": [-900, 900, -900, 900] } } ] }
                """
            )
        );

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Equal(drawn, verdict.MaxRequestBytes > 1_000_000);
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Target, input, FuzzOracle.TheoryDeadline);
    }
}

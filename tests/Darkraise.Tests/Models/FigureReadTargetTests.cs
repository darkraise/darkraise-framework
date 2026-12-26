using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Models;
using Darkraise.Models.Building;
using Xunit;

namespace Darkraise.Tests.Models;

public sealed class FigureReadTargetTests
{
    private const string Box =
        """{ "name": "box", "shape": "loft", "rows": { "8": [-10, 10, -10, 10], "60": [-10, 10, -10, 10] } }""";

    private static FuzzTarget Target => FuzzTargets.Find("figure-read")!;

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        Assert.Equal(["Darkraise.Models.Building", "Darkraise.Models.Comparing"], Target.InstrumentPrefixes);
        Assert.Equal("figure-read.dict", Target.Dictionary);
        Assert.False(Target.SelfTest);
        Assert.Contains("src/Darkraise/Models/Building", Target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/Comparing", Target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/FigureReadTarget.cs", Target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/figure-read/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(StringComparer.Ordinal),
        ];

    // The peak-* seeds are the costliest inputs found within the target's limits: hundreds of sheets laid on a skin and
    // hundreds of pieces in one melt.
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
        // A picture of nobody's: what matters is that it is asked for, after the parts were read.
        Exception? error = Record.Exception(() =>
            FigureBuilder.Build(FigureFile.Read(json, path => throw new FileNotFoundException(path), FigureReadTarget.Limits))
        );

        switch (name)
        {
            case "too-much.json":
                Assert.IsType<ModelLimitExceededException>(error);
                break;
            case "misspelt.json" or "views-alone.json":
                Assert.IsType<MalformedFileException>(error);
                break;
            case "painted.bin" or "views.json" or "views-file.json":
                Assert.IsType<FileNotFoundException>(Assert.IsType<MalformedFileException>(error).InnerException);
                break;
            default:
                Assert.Null(error);
                break;
        }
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

using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// The fuzz targets of the shaping and Unicode modules: what they cover, that the commit-gate fonts and their stores' seeds
/// pass them, that the costliest inputs stay inside their deadline and budgets, and that a broken promise is a finding.
/// </summary>
public sealed class TextTargetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("text-shaping", "TextShapingTarget.cs")]
    [InlineData("text-paragraph", "TextParagraphTarget.cs")]
    public void Every_file_of_the_modules_counts_as_the_targets_code(string id, string file)
    {
        FuzzTarget target = Target(id);
        string root = Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..");
        foreach (
            string module in (string[])["src/Darkraise/Text/Fonts", "src/Darkraise/Text/Shaping", "src/Darkraise/Text/Unicode"]
        )
        {
            string folder = Path.Combine(root, module);
            // Making a subset is no part of reading a font, and font-subset runs it.
            string[] parts =
            [
                .. Directory.EnumerateDirectories(folder).Where(part => Path.GetFileName(part) != "Subsetting"),
                .. Directory.EnumerateFiles(folder, "*.cs"),
            ];
            Assert.Equal(
                parts.Select(part => $"{module}/{Path.GetFileName(part)}").Order(StringComparer.Ordinal),
                target
                    .SourcePaths.Where(path => path.StartsWith(module + "/", StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal)
            );
        }

        Assert.Contains($"tests/Darkraise.Imaging.Testing/Fuzzing/{file}", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/TextRun.cs", target.SourcePaths);
        Assert.Equal(["Darkraise.Text.Shaping", "Darkraise.Text.Unicode"], target.InstrumentPrefixes);
        Assert.Equal($"{id}.dict", target.Dictionary);
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Every_commit_gate_font_passes()
    {
        ShapingSet set = ShapingCorpus.Sets.Single(s => s.Corpus == ShapingCorpus.Commit);
        using var oracle = new FuzzOracle();

        foreach (string font in set.Fonts.Keys.Order(StringComparer.Ordinal))
        {
            ShapingCorpus.Require(ShapingCorpus.Commit, font);
            byte[] input = File.ReadAllBytes(ShapingCorpus.Path(ShapingCorpus.Commit, font));
            FuzzVerdict verdict = oracle.Evaluate(Target("text-shaping"), input, FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{font}: {verdict.Kind} {verdict.Message}\n{verdict.StackTrace}");
        }
    }

    // A seed the target refuses would start a campaign nowhere.
    [Theory]
    [InlineData("text-shaping")]
    [InlineData("text-paragraph")]
    public void Every_seed_is_read_to_its_end(string id)
    {
        string[] seeds = Directory.GetFiles(Store(id, "seeds"));
        Assert.NotEmpty(seeds);
        using var oracle = new FuzzOracle();

        foreach (string seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(Target(id), File.ReadAllBytes(seed), FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null,
                $"{seed}: {verdict.Kind} {verdict.Message}"
            );
        }
    }

    [Fact]
    public void The_seeds_are_what_ShapingPeakInputs_writes()
    {
        (string Name, byte[] Data)[] expected = [.. ShapingPeakInputs.Seeds, ("fuzz-worst.otf", ShapingPeakInputs.Font())];
        Assert.Equal(
            expected.Select(seed => seed.Name).Order(StringComparer.Ordinal),
            Directory.GetFiles(Store("text-shaping", "seeds")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        foreach ((string name, byte[] data) in expected)
        {
            Assert.True(File.ReadAllBytes(Store("text-shaping", Path.Combine("seeds", name))).AsSpan().SequenceEqual(data), name);
        }

        Assert.Equal(
            ["fuzz-worst.txt", "mixed.txt", "right-to-left.txt", "vertical.txt"],
            Directory.GetFiles(Store("text-paragraph", "seeds")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        Assert.True(
            File.ReadAllBytes(Store("text-paragraph", "seeds/mixed.txt"))
                .AsSpan()
                .SequenceEqual(ShapingPeakInputs.ParagraphSeed())
        );
    }

    [Theory]
    [InlineData("text-shaping", "fuzz-worst.otf", 16L << 20)]
    [InlineData("text-paragraph", "fuzz-worst.txt", 256L << 20)]
    public void The_costliest_inputs_stay_inside_the_deadline_and_the_budgets(string id, string seed, long least)
    {
        byte[] input = id == "text-shaping" ? ShapingPeakInputs.Font() : ShapingPeakInputs.Paragraphs();
        Assert.True(input.Length <= 1_048_576, $"the input has {input.Length} bytes");
        Assert.True(
            File.ReadAllBytes(Store(id, Path.Combine("seeds", seed))).AsSpan().SequenceEqual(input),
            $"seeds/{seed} is not what ShapingPeakInputs writes"
        );
        using var oracle = new FuzzOracle();

        FuzzVerdict verdict = oracle.Evaluate(Target(id), input, FuzzOracle.TheoryDeadline);

        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{verdict.Kind}: {verdict.Message}");
        // A campaign runs a Release build; a Debug one is several times slower.
        if (typeof(TextShaper).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true)
            Assert.True(verdict.Elapsed < FuzzOracle.RunDeadline, $"the run took {verdict.Elapsed}");
        // The input did take the work it is written for.
        Assert.InRange(verdict.BufferBytes, least, Target(id).Budgets.BufferBudget);
    }

    [Fact]
    public void A_font_past_the_input_ceiling_is_not_read()
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(
            Target("text-shaping"),
            new byte[FontRun.MaxFileBytes + 1],
            FuzzOracle.TheoryDeadline
        );
        Assert.Equal((FuzzKind.Pass, null, 0), (verdict.Kind, verdict.Message, verdict.BufferBytes));
    }

    // An ArgumentException means the target, or the module, broke a documented range.
    [Fact]
    public void Only_the_documented_refusals_are_expected()
    {
        Assert.True(TextRun.IsExpected(new MalformedFileException("")));
        Assert.True(TextRun.IsExpected(new UnsupportedFormatException("")));
        Assert.True(TextRun.IsExpected(new LimitExceededException("")));
        Assert.False(TextRun.IsExpected(new ArgumentException("")));
        Assert.False(TextRun.IsExpected(new InvalidOperationException()));
    }

    [Fact]
    public void The_fonts_built_in_code_map_what_they_say()
    {
        ShapingFont latin = TextRun.Load(TextRun.LatinFont, Token);
        ShapingFont every = TextRun.Load(TextRun.EveryCharacterFont, Token);

        Assert.Equal((66, 600f), Glyph(latin, "a"));
        Assert.Equal((0, 500f), Glyph(latin, "\u05D0"));
        Assert.Equal((1, 1_000f), Glyph(every, "\U0010FFFD"));

        static (int, float) Glyph(ShapingFont font, string text)
        {
            ShapedGlyph glyph = ShapingLimitsTests.Shape(font, text).Glyphs.Span[0];
            return (glyph.GlyphId, glyph.XAdvance);
        }
    }

    [Theory]
    [InlineData(ShapingDirection.LeftToRight, new[] { 0, 2, 1 }, ShapingClusterLevel.MonotoneGraphemes, false)]
    [InlineData(ShapingDirection.LeftToRight, new[] { 0, 2, 1 }, ShapingClusterLevel.MonotoneCharacters, false)]
    [InlineData(ShapingDirection.LeftToRight, new[] { 0, 2, 1 }, ShapingClusterLevel.Characters, true)]
    [InlineData(ShapingDirection.LeftToRight, new[] { 0, 2, 1 }, ShapingClusterLevel.Graphemes, true)]
    [InlineData(ShapingDirection.RightToLeft, new[] { 2, 1, 1 }, ShapingClusterLevel.MonotoneGraphemes, true)]
    [InlineData(ShapingDirection.RightToLeft, new[] { 0, 1, 2 }, ShapingClusterLevel.MonotoneGraphemes, false)]
    [InlineData(ShapingDirection.LeftToRight, new[] { 0, 1, 3 }, ShapingClusterLevel.Characters, false)]
    [InlineData(ShapingDirection.LeftToRight, new[] { -1, 1, 2 }, ShapingClusterLevel.Characters, false)]
    public void Clusters_out_of_their_order_or_the_run_are_a_finding(
        ShapingDirection direction,
        int[] clusters,
        ShapingClusterLevel level,
        bool holds
    )
    {
        GlyphRun run = Run(
            direction,
            [.. clusters.Select(cluster => new ShapedGlyph(1, cluster, 500, 0, 0, 0, ShapedGlyphFlags.None))]
        );

        Exception? error = Record.Exception(() => TextRun.CheckRun(run, level));

        Assert.Equal(holds, error is null);
    }

    [Fact]
    public void A_glyph_placed_at_no_number_is_a_finding()
    {
        GlyphRun run = Run(ShapingDirection.LeftToRight, [new ShapedGlyph(1, 0, float.NaN, 0, 0, 0, ShapedGlyphFlags.None)]);

        Assert.Throws<InvalidOperationException>(() => TextRun.CheckRun(run, ShapingClusterLevel.Characters));
    }

    [Theory]
    [InlineData(0, 5, 5, 3, true)]
    [InlineData(0, 5, 4, 3, false)]
    [InlineData(0, 5, 5, 4, false)]
    [InlineData(0, 3, 3, 3, true)]
    public void Lines_out_of_the_text_are_a_finding(int start1, int length1, int start2, int length2, bool holds)
    {
        TextLine[] lines = [new(start1, length1, 0, 0, 0, [], false), new(start2, length2, 0, 0, 0, [], false)];

        Exception? error = Record.Exception(() => TextRun.CheckLines(lines, 8));

        Assert.Equal(holds, error is null);
    }

    [Fact]
    public void A_text_of_every_kind_of_segment_holds_its_promises()
    {
        string text = System.Text.Encoding.Unicode.GetString(ShapingPeakInputs.ParagraphSeed());

        TextRun.CheckSegments(text, Token);
        TextRun.CheckSegments("", Token);
    }

    private static GlyphRun Run(ShapingDirection direction, ShapedGlyph[] glyphs) =>
        new(LineFonts.Create((0x61, 0x7A, 500)), direction, UnicodeScript.Latin, 0, 3, glyphs);

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no {id}");

    private static string Store(string id, string part) => VerificationAssets.Path(Path.Combine("fuzz", id, part));
}

using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Tests.Web.Fonts;
using Xunit;

namespace Darkraise.Tests.Web;

[Trait("Category", "Webview")]
public sealed class PageFontTargetTests
{
    private static string Store => VerificationAssets.Path("fuzz/page-font");

    // The seeds made in code; the others are copies of fonts of the repository.
    private static IReadOnlyDictionary<string, byte[]> Made { get; } =
        new Dictionary<string, byte[]>
        {
            ["made-colours.ttf"] = new TestFont { Colored = 'C' }
                .With("AB", 600)
                .With("C", 700)
                .Bytes(),
            ["made-ligature.ttf"] = new TestFont { Ligature = "fi" }
                .With("ABCfixyz ", 500)
                .Bytes(),
            ["made-weights.ttf"] = new TestFont { Axis = "wght" }
                .With("ABCxyz ", 500)
                .Bytes(),
        };

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(Path.Combine(Store, "seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Fact]
    public void The_target_is_registered_with_the_code_between_a_file_and_its_glyphs()
    {
        FuzzTarget target = FuzzTargets.Find("page-font")!;

        Assert.Equal(
            [
                "Darkraise.Web.Fonts",
                "Darkraise.Graphics.Text",
                "Darkraise.Text.Fonts",
                "Darkraise.Text.Shaping",
                "Darkraise.Text.Unicode",
            ],
            target.InstrumentPrefixes
        );
        Assert.Equal("page-font.dict", target.Dictionary);
        Assert.True(File.Exists(Path.Combine(Store, "page-font.dict")));
        Assert.False(target.SelfTest);
        foreach (
            string source in new[] { "src/Darkraise/Web/Fonts", "src/Darkraise/Graphics/Text", "src/Darkraise/Text/Fonts/Sfnt" }
        )
            Assert.Contains(source, target.SourcePaths);
        string root = Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..");
        Assert.All(target.SourcePaths, path => Assert.True(Path.Exists(Path.Combine(root, path)), path));
    }

    [Fact]
    public void The_seeds_made_in_code_are_what_it_makes()
    {
        Assert.Equal(
            Made.Keys.Order(StringComparer.Ordinal),
            Seeds
                .Select(row => row.Data)
                .Where(name => name.StartsWith("made-", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
        );
        foreach ((string name, byte[] font) in Made)
            Assert.True(File.ReadAllBytes(Path.Combine(Store, "seeds", name)).AsSpan().SequenceEqual(font), name);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_is_set_and_drawn(string name)
    {
        byte[] font = File.ReadAllBytes(Path.Combine(Store, "seeds", name));

        Assert.NotEqual(0, PageFontTarget.Draw(font, TestContext.Current.CancellationToken));
        FuzzVerdict verdict = Evaluate(font);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
    }

    // The costliest font of the shaping target, near the largest file.
    [Fact]
    public void The_costliest_font_stays_inside_the_budgets()
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path("fuzz/text-shaping/seeds/fuzz-worst.otf")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
    }

    [Fact]
    public void What_is_no_font_or_cut_or_changed_passes_too()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate("no font at all"u8.ToArray()).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate(new byte[PageFontTarget.MaxFileBytes + 1]).Kind);
        byte[] font = Made["made-colours.ttf"];
        Assert.Equal(FuzzKind.Pass, Evaluate(font[..^40]).Kind);
        var numbers = new Random(7);
        for (int i = 0; i < 60; i++)
        {
            byte[] changed = [.. font];
            for (int k = 0; k < 3; k++)
                changed[numbers.Next(changed.Length)] = (byte)numbers.Next(256);
            FuzzVerdict verdict = Evaluate(changed);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{i}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        }
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("page-font")!, input, FuzzOracle.TheoryDeadline);
    }
}

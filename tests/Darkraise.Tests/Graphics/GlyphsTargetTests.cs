using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class GlyphsTargetTests
{
    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/graphics-glyphs/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(),
        ];

    [Fact]
    public void The_target_is_registered_with_its_sources()
    {
        FuzzTarget? target = FuzzTargets.Find("graphics-glyphs");

        Assert.NotNull(target);
        Assert.Equal(
            ["Darkraise.Graphics.Text", "Darkraise.Text.Fonts.Bitmaps", "Darkraise.Text.Fonts.Color"],
            target.InstrumentPrefixes
        );
        Assert.Null(target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Graphics/Text", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/GraphicsGlyphsTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name) =>
        AssertPasses(File.ReadAllBytes(VerificationAssets.Path($"fuzz/graphics-glyphs/seeds/{name}")), name);

    // One byte changed in each, within the font's own tables or the colours and bitmaps.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_damaged_seed_passes(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/graphics-glyphs/seeds/{name}"));
        var random = new Random(2026);
        for (int i = 0; i < 60; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(seed.Length);
            damaged[at] = (byte)random.Next(256);
            AssertPasses(damaged, $"{name}, byte {at} set to {damaged[at]}");
        }
    }

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("graphics-glyphs")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

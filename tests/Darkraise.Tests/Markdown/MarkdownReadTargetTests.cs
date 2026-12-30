using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Markdown;

public sealed class MarkdownReadTargetTests
{
    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/markdown-read/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(),
        ];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("markdown-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Documents.Markdown", "Darkraise.Text.Html.Sanitizing"], target.InstrumentPrefixes);
        Assert.Equal("markdown-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Documents/Markdown", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/MarkdownReadTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_with_all_options_and_damaged(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/markdown-read/seeds/{name}"));
        AssertPasses(seed, name);
        // The first byte holds the options; there is nothing after it to damage.
        if (seed.Length < 2)
            return;
        var random = new Random(2026);
        for (int i = 0; i < 40; i++)
        {
            byte[] damaged = [.. seed];
            damaged[0] = (byte)i;
            int at = random.Next(1, seed.Length);
            damaged[at] = damaged[random.Next(1, seed.Length)];
            AssertPasses(damaged, $"{name}, options {i}, byte {at} set to {damaged[at]}");
        }
    }

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("markdown-read")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

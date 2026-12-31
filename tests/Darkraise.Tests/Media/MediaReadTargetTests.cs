using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Media;

public sealed class MediaReadTargetTests
{
    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/media-read/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("media-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Media"], target.InstrumentPrefixes);
        Assert.Equal("media-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Media", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/MediaReadTarget.cs", target.SourcePaths);
    }

    [Fact]
    public void The_seeds_are_those_of_the_target()
    {
        SortedDictionary<string, byte[]> seeds = MediaReadTarget.Seeds();

        Assert.Equal(seeds.Keys.Order(StringComparer.Ordinal), Seeds.Select(row => row.Data).Order(StringComparer.Ordinal));
        Assert.All(
            seeds,
            seed => Assert.Equal(seed.Value, File.ReadAllBytes(VerificationAssets.Path($"fuzz/media-read/seeds/{seed.Key}")))
        );
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_whole_and_damaged(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/media-read/seeds/{name}"));
        AssertPasses(seed, name);
        var random = new Random(2026);
        for (int i = 0; i < 40; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(1, seed.Length);
            damaged[at] = damaged[random.Next(1, seed.Length)];
            AssertPasses(damaged, $"{name}, change {i}, byte {at} set to {damaged[at]}");
        }
    }

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("media-read")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

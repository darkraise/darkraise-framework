using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Audio;

public sealed class AudioTagsTargetTests
{
    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/audio-tags/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("audio-tags");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Audio"], target.InstrumentPrefixes);
        Assert.Equal("audio-tags.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Audio/Metadata", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/AudioTagsTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_whole_and_damaged(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/audio-tags/seeds/{name}"));
        AssertPasses(seed, name);
        var random = new Random(2026);
        for (int i = 0; i < 100; i++)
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
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("audio-tags")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

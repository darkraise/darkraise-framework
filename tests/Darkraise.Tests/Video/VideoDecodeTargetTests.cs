using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Video;

public sealed class VideoDecodeTargetTests
{
    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/video-decode/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(),
        ];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("video-decode");

        Assert.NotNull(target);
        Assert.Equal(
            ["Darkraise.Video", "Darkraise.Imaging.Codecs.Avif.Av1", "Darkraise.Imaging.Codecs.Heic.Hevc"],
            target.InstrumentPrefixes
        );
        Assert.Equal("video-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Video", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Avif/Av1", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heic/Hevc", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/VideoDecodeTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_whole_and_damaged(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/video-decode/seeds/{name}"));
        AssertPasses(seed, name);
        var random = new Random(2026);
        for (int i = 0; i < 40; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(1, seed.Length);
            damaged[at] = (byte)random.Next();
            AssertPasses(damaged, $"{name}, change {i}, byte {at} set to {damaged[at]}");
        }
    }

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("video-decode")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

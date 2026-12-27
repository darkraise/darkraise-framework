using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Documents.Djvu;

public sealed class DjvuReadTargetTests
{
    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/djvu-read/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("djvu-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Documents.Djvu"], target.InstrumentPrefixes);
        Assert.Equal("djvu-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Documents/Djvu", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/DjvuReadTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name) => AssertPasses(Read(name), name);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_damaged_seed_passes(string name)
    {
        byte[] seed = Read(name);
        var random = new Random(2026);
        for (int i = 0; i < 20; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(seed.Length);
            damaged[at] = (byte)random.Next(256);
            AssertPasses(damaged, $"{name}, byte {at} set to {damaged[at]}");
        }
    }

    private static byte[] Read(string name) => File.ReadAllBytes(VerificationAssets.Path($"fuzz/djvu-read/seeds/{name}"));

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("djvu-read")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

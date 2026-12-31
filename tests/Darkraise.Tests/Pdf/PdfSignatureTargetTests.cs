using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfSignatureTargetTests
{
    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/pdf-signature/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(),
        ];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("pdf-signature");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Pdf"], target.InstrumentPrefixes);
        Assert.Equal("pdf-signature.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Pdf", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/PdfSignatureTarget.cs", target.SourcePaths);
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
            // A digit changes numbers, which leaves more files whole than any byte does.
            damaged[at] = (byte)(char.IsAsciiDigit((char)seed[at]) ? '0' + random.Next(10) : random.Next(32, 127));
            AssertPasses(damaged, $"{name}, byte {at} set to {(char)damaged[at]}");
        }
    }

    private static byte[] Read(string name) => File.ReadAllBytes(VerificationAssets.Path($"fuzz/pdf-signature/seeds/{name}"));

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("pdf-signature")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

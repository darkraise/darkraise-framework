using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Epub;

public sealed class BookPagesTargetTests
{
    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/book-pages/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("book-pages");

        Assert.NotNull(target);
        Assert.Contains("Darkraise.Documents.Rendering", target.InstrumentPrefixes);
        Assert.Equal("book-pages.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Layout/Paging", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/BookPagesTarget.cs", target.SourcePaths);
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
            damaged[at] = (byte)random.Next(32, 127);
            AssertPasses(damaged, $"{name}, byte {at} set to {(char)damaged[at]}");
        }
    }

    [Theory]
    [InlineData("\u05D0a1(")]
    [InlineData("<bdi>\u05D0\u05B8)</bdi> ")]
    [InlineData("<b dir=\"ltr\">\u0644</b>\u0627<i>\u0651</i>")]
    public void Many_short_runs_pass(string unit)
    {
        const string Start = "<html xmlns=\"http://www.w3.org/1999/xhtml\" dir=\"rtl\"><body><p>",
            End = "</p></body></html>";
        int count = (BookPagesTarget.MaxFileBytes - Start.Length - End.Length) / Encoding.UTF8.GetByteCount(unit);

        AssertPasses(Encoding.UTF8.GetBytes(Start + string.Concat(Enumerable.Repeat(unit, count)) + End), unit);
    }

    private static byte[] Read(string name) => File.ReadAllBytes(VerificationAssets.Path($"fuzz/book-pages/seeds/{name}"));

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("book-pages")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}

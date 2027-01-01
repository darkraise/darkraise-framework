using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

public sealed class WebLayoutTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("web-layout");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Layout", "Darkraise.Css"], target.InstrumentPrefixes);
        Assert.Equal("web-layout.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Layout", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/WebLayoutTarget.cs", target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/web-layout/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name)
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-layout/seeds/{name}")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Fact]
    public void Invalid_utf8_and_an_empty_input_pass()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate([0xFF, 0x3C, 0xC0, 0x80, 0x3E, 0x00]).Kind);
    }

    // Dense pages within the 1 MiB cap, cut at the node cap: cells, nested flex items, grid items, words, and spans
    // that overlap. Text of ever changing direction has an item for each change, so less of it fits.
    [Theory]
    [InlineData("<table>", "<td>x")]
    [InlineData("<table style=border-collapse:collapse>", "<tr><td colspan=1000 rowspan=0>")]
    [InlineData("", "<div style=display:flex>x")]
    [InlineData("<div style=display:grid;grid-template-columns:repeat(100,auto)>", "<i>x</i>")]
    [InlineData("<p>", "word ")]
    [InlineData("<p dir=rtl>", "\u05D0\u05D1 ")]
    [InlineData("<p dir=rtl>", "\u05D0\u05D1\u05D2 abc (1) ", 2)]
    [InlineData("<p dir=rtl>", "\u05D0a1(", 4)]
    [InlineData("<p>", "<bdi dir=rtl>\u05D0a")]
    [InlineData("<p style=text-align:justify>", "<bdo dir=rtl>a</bdo> \u0628\u0651")]
    [InlineData("<table dir=rtl style=border-collapse:collapse>", "<tr><td colspan=1000 rowspan=0 dir=auto>")]
    public void The_peak_inputs_pass_within_the_heap_ceiling(string prefix, string unit, int share = 1)
    {
        int count =
            ((WebLayoutTarget.MaxFileBytes / share) - Encoding.UTF8.GetByteCount(prefix)) / Encoding.UTF8.GetByteCount(unit);
        string html = prefix + string.Concat(Enumerable.Repeat(unit, count));

        FuzzVerdict verdict = Evaluate(Encoding.UTF8.GetBytes(html));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("web-layout")!, input, FuzzOracle.TheoryDeadline);
    }
}

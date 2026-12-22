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
    // that overlap.
    [Theory]
    [InlineData("<table>", "<td>x")]
    [InlineData("<table style=border-collapse:collapse>", "<tr><td colspan=1000 rowspan=0>")]
    [InlineData("", "<div style=display:flex>x")]
    [InlineData("<div style=display:grid;grid-template-columns:repeat(100,auto)>", "<i>x</i>")]
    [InlineData("<p>", "word ")]
    public void The_peak_inputs_pass_within_the_heap_ceiling(string prefix, string unit)
    {
        var html = new StringBuilder(prefix);
        while (html.Length < WebLayoutTarget.MaxFileBytes - unit.Length)
            html.Append(unit);

        FuzzVerdict verdict = Evaluate(Encoding.ASCII.GetBytes(html.ToString()));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("web-layout")!, input, FuzzOracle.TheoryDeadline);
    }
}

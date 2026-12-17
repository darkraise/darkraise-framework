using System.Globalization;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Svg;

public sealed class SvgReadTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("svg-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Imaging.Svg"], target.InstrumentPrefixes);
        Assert.Equal("svg-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Svg", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/SvgReadTarget.cs", target.SourcePaths);
    }

    [Fact]
    public void The_fixture_passes()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fixtures"), "svg", "landscape.svg"));

        FuzzVerdict verdict = Evaluate(file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Theory]
    [InlineData("<html/>")]
    [InlineData("<svg")]
    [InlineData("<!DOCTYPE svg [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">]><svg>&b;</svg>")]
    public void A_refused_document_passes(string document)
    {
        FuzzVerdict verdict = Evaluate(Encoding.UTF8.GetBytes(document));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    // The most a document can make the reader keep within the input cap: a distinct element name every few bytes,
    // each held in the name list, the set and the XML reader's name table.
    [Fact]
    public void The_peak_input_passes_within_its_heap_ceiling()
    {
        var file = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\">");
        int names = 0;
        while (file.Length < SvgReadTarget.MaxFileBytes - 32)
            file.Append(CultureInfo.InvariantCulture, $"<e{names++:x}/>");
        file.Append("</svg>");

        FuzzVerdict verdict = Evaluate(Encoding.ASCII.GetBytes(file.ToString()));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(
            verdict.HeapBytes > names * 16L,
            $"the peak input allocated only {verdict.HeapBytes} bytes for {names} names"
        );
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("svg-read")!, input, FuzzOracle.TheoryDeadline);
    }
}

using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

public sealed class CssParseTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("css-parse");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Css"], target.InstrumentPrefixes);
        Assert.Equal("css-parse.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Css", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/CssParseTarget.cs", target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/css-parse/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name)
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path($"fuzz/css-parse/seeds/{name}")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Fact]
    public void Invalid_utf8_and_an_empty_input_pass()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate([0xFF, 0x7B, 0xC0, 0x80, 0x7D, 0x00]).Kind);
    }

    // The densest inputs within the 1 MiB cap: a token every two bytes (numbers, which each allocate a token, and
    // idents), a rule every three bytes (past the rule cap), a declaration every four, an escape every five, functions
    // and blocks nested far past the nesting cap, a declaration that fails and is read again as a rule, and a string,
    // a URL and a comment that never end.
    [Theory]
    [InlineData("", "1 ")]
    [InlineData("", "a ")]
    [InlineData("", "a{}")]
    [InlineData("a{", "b:c;")]
    [InlineData("a{b:", "\\31 ")]
    [InlineData("a{b:", "f(")]
    [InlineData("", "a{")]
    [InlineData("a{", "b:c{")]
    [InlineData("a{width:", "calc(")]
    [InlineData("a{grid:", "repeat(2,1px)")]
    [InlineData("a{background:", "linear-gradient(red,red),")]
    [InlineData("@media ", "(1px<width),")]
    [InlineData("@supports ", "(")]
    [InlineData("@container ", "(not ")]
    [InlineData("a{b:'", "x")]
    [InlineData("a{b:url(", "x")]
    [InlineData("/*", "x")]
    public void The_peak_inputs_pass_within_the_heap_ceiling(string prefix, string unit)
    {
        var css = new StringBuilder(prefix);
        while (css.Length < CssParseTarget.MaxFileBytes - unit.Length)
            css.Append(unit);

        byte[] input = Encoding.ASCII.GetBytes(css.ToString());
        FuzzVerdict verdict = Evaluate(input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.HeapBytes > input.Length, $"the input allocated only {verdict.HeapBytes} bytes");
    }

    // Selectors at the 1 MiB cap, each closed by a block so the target parses and matches them: one compound of
    // classes, one complex selector of compounds, a list of half a million selectors, argument lists nested past the
    // cap, and nesting selectors that double per nested rule.
    [Theory]
    [InlineData("", ".a", "{}")]
    [InlineData("", "a ", "{}")]
    [InlineData("", "a,", "a{}")]
    [InlineData("", ":is(a,", "{}")]
    [InlineData("", ":has(a ", "{}")]
    [InlineData(".a", "{& &", "")]
    public void The_peak_selectors_pass_within_the_heap_ceiling(string prefix, string unit, string suffix)
    {
        var css = new StringBuilder(prefix);
        while (css.Length < CssParseTarget.MaxFileBytes - unit.Length - suffix.Length)
            css.Append(unit);
        css.Append(suffix);

        FuzzVerdict verdict = Evaluate(Encoding.ASCII.GetBytes(css.ToString()));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("css-parse")!, input, FuzzOracle.TheoryDeadline);
    }
}

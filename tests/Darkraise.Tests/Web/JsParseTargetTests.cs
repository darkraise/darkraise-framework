using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

public sealed class JsParseTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("js-parse");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Scripting"], target.InstrumentPrefixes);
        Assert.Equal("js-parse.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Scripting", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/JsParseTarget.cs", target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/js-parse/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name)
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path($"fuzz/js-parse/seeds/{name}")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Fact]
    public void Invalid_utf8_and_an_empty_input_pass()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate([0xFF, 0x28, 0xC0, 0x80, 0x29, 0x00]).Kind);
    }

    // The densest inputs within the 1 MiB cap: a node every two bytes (statements, array elements, template parts,
    // object properties, declarations), a scope per four bytes (blocks), and a string, template, comment and regular
    // expression that never end. Then the parsers an engine runs: patterns, JSON and dates.
    [Theory]
    [InlineData("", "a;")]
    [InlineData("[", "1,")]
    [InlineData("`", "${a}")]
    [InlineData("({", "a,")]
    [InlineData("var ", "a,")]
    [InlineData("", "{let a}")]
    [InlineData("", "(a)=>a;")]
    [InlineData("a='", "x")]
    [InlineData("`", "x")]
    [InlineData("/*", "x")]
    [InlineData("a=/", "x")]
    [InlineData("\u0001\n", "(")]
    [InlineData("\u0001g\n", "(a*)*")]
    [InlineData("\u0002", "[")]
    [InlineData("\u0002[", "1,")]
    [InlineData("\u0003", "1 ")]
    [InlineData("\u0004", "export{a};")]
    [InlineData("\u0004", "import'a';")]
    [InlineData("\u0005", "a,")]
    [InlineData("\u0006", "a;")]
    [InlineData("\u0007", "9")]
    [InlineData("\u00070x", "f")]
    [InlineData("\u0001v\n", "[a--")]
    public void The_peak_inputs_pass_within_the_heap_ceiling(string prefix, string unit)
    {
        var source = new StringBuilder(prefix);
        while (source.Length < JsParseTarget.MaxFileBytes - unit.Length)
            source.Append(unit);

        byte[] input = Encoding.ASCII.GetBytes(source.ToString());
        FuzzVerdict verdict = Evaluate(input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("js-parse")!, input, FuzzOracle.TheoryDeadline);
    }
}

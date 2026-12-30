using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

public sealed class HtmlParseTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("html-parse");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Text.Html"], target.InstrumentPrefixes);
        Assert.Equal("html-parse.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Text/Html/Parsing", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/HtmlParseTarget.cs", target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/html-parse/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name)
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(VerificationAssets.Path($"fuzz/html-parse/seeds/{name}")));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Invalid_utf8_and_an_empty_body_pass_in_every_mode(byte selector)
    {
        Assert.Equal(FuzzKind.Pass, Evaluate([selector]).Kind);
        Assert.Equal(FuzzKind.Pass, Evaluate([selector, 0xFF, 0x3C, 0xC0, 0x80, 0x3E]).Kind);
    }

    // The densest inputs within the 1 MiB cap: an element every three bytes (formatting elements, which the parser
    // also keeps in its list of active formatting elements), a block every five bytes past the depth cap, 1,200
    // attributes an element (past the cap of 1,024), text split by an ignored end tag, a paragraph that reopens its
    // formatting element, and the 42 formatting elements the list keeps reopened by every four bytes, which only the
    // target's node cap stops.
    [Theory]
    [InlineData("", "<i>")]
    [InlineData("", "<div>")]
    [InlineData("", "attributes")]
    [InlineData("", "a</x>")]
    [InlineData("", "<p><b>x</p>")]
    [InlineData("formatting", "<p>x")]
    public void The_peak_inputs_pass_within_the_heap_ceiling(string prefix, string unit)
    {
        var markup = new StringBuilder();
        if (prefix == "formatting")
        {
            foreach (
                string name in new[]
                {
                    "a",
                    "b",
                    "big",
                    "code",
                    "em",
                    "font",
                    "i",
                    "nobr",
                    "s",
                    "small",
                    "strike",
                    "strong",
                    "tt",
                    "u",
                }
            )
                markup.Insert(0, $"<{name}><{name}><{name}>");
        }

        if (unit == "attributes")
        {
            while (markup.Length < HtmlParseTarget.MaxFileBytes - 8_000)
            {
                markup.Append("<p");
                for (var i = 0; i < 1_200; i++)
                    markup.Append(" a").Append(i);
                markup.Append('>');
            }
        }
        else
        {
            while (markup.Length < HtmlParseTarget.MaxFileBytes - 1 - unit.Length)
                markup.Append(unit);
        }

        byte[] input = [0, .. Encoding.ASCII.GetBytes(markup.ToString())];
        FuzzVerdict verdict = Evaluate(input);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.HeapBytes > input.Length, $"the input allocated only {verdict.HeapBytes} bytes");
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("html-parse")!, input, FuzzOracle.TheoryDeadline);
    }
}

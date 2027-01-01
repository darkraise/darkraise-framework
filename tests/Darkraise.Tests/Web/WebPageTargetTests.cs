using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

[Trait("Category", "Webview")]
public sealed class WebPageTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget target = FuzzTargets.Find("web-page")!;

        Assert.Equal(["Darkraise.Web", "Darkraise.Scripting.Runtime"], target.InstrumentPrefixes);
        Assert.Equal("web-page.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        string root = Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..");
        Assert.All(target.SourcePaths, path => Assert.True(Path.Exists(Path.Combine(root, path)), path));
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/web-page/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name) =>
        Passes(File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-page/seeds/{name}")));

    [Fact]
    public void Every_mode_has_a_seed() =>
        Assert.Equal(
            Enumerable.Range(0, 7),
            Seeds
                .Select(row => (int)File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-page/seeds/{row.Data}"))[0])
                .Distinct()
                .Order()
        );

    // The two modes that go through a page are silent when its script ends before.
    [Fact]
    public void The_seeds_of_pages_are_answered()
    {
        string Text(string name) =>
            Encoding.UTF8.GetString(File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-page/seeds/{name}"))[1..]);

        foreach (string name in new[] { "axes.txt", "functions.txt", "paths.txt" })
            Assert.Equal("true", WebPageTarget.Find(Text(name)));
        foreach (string name in new[] { "shared.js", "value.js" })
            Assert.Equal("true", WebPageTarget.Clone(Text(name)));
    }

    [Fact]
    public void Invalid_utf8_and_an_empty_input_pass()
    {
        Passes([]);
        for (byte mode = 0; mode < 7; mode++)
        {
            Passes([mode]);
            Passes([mode, 0xFF, 0x28, 0xC0, 0x80, 0x0A, 0x00, 0xED, 0xA0, 0x80, 0x0A]);
        }
    }

    // The densest input of each mode, as long as one may be.
    [Theory]
    [InlineData(0, "form-data;boundary=a\n--a\r\n", "Content-Disposition:form-data;name=\r\n\r\n\r\n--a\r\n")]
    [InlineData(0, "form-data;boundary=a\n--a\r\n", "a:\r\n")]
    [InlineData(0, "", ";a=")]
    [InlineData(1, "", "<a>")]
    [InlineData(1, "<a>", "<b/>")]
    [InlineData(1, "<a>", "&lt;")]
    [InlineData(1, "", "<a xmlns='b'>")]
    [InlineData(2, "", "a,b ")]
    [InlineData(2, "a 1w\n", "1px,")]
    [InlineData(2, "a 1w\n", "(")]
    [InlineData(2, "\n\n", "not (")]
    [InlineData(2, "\n\n\n\n", "sha256-a ")]
    [InlineData(3, "", "<b>")]
    [InlineData(3, "<script>", "</")]
    [InlineData(3, "", "&")]
    [InlineData(3, "", "<svg></svg>")]
    [InlineData(4, "", "{\"imports\":")]
    [InlineData(4, "", "[")]
    [InlineData(4, "{}\n{}\n", "a")]
    public void The_peak_inputs_pass_within_the_budgets(int mode, string prefix, string unit)
    {
        var text = new StringBuilder(prefix);
        while (text.Length < WebPageTarget.MaxInputBytes - 1 - unit.Length)
            text.Append(unit);
        Passes([(byte)mode, .. Encoding.Latin1.GetBytes(text.ToString())]);
    }

    private static void Passes(byte[] input)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("web-page")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
    }
}

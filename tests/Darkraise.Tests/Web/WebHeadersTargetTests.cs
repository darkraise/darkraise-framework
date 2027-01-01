using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Web;

[Trait("Category", "Webview")]
public sealed class WebHeadersTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget target = FuzzTargets.Find("web-headers")!;

        Assert.Equal(["Darkraise.Web", "Darkraise.Text.Html.Parsing"], target.InstrumentPrefixes);
        Assert.Equal("web-headers.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        string root = Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..");
        Assert.All(target.SourcePaths, path => Assert.True(Path.Exists(Path.Combine(root, path)), path));
    }

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/web-headers/seeds")).Select(file => Path.GetFileName(file)).Order()];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name) =>
        Passes(File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-headers/seeds/{name}")));

    [Fact]
    public void Every_mode_has_a_seed() =>
        Assert.Equal(
            Enumerable.Range(0, 8),
            Seeds
                .Select(row => (int)File.ReadAllBytes(VerificationAssets.Path($"fuzz/web-headers/seeds/{row.Data}"))[0])
                .Distinct()
                .Order()
        );

    [Fact]
    public void Invalid_utf8_and_an_empty_input_pass()
    {
        Passes([]);
        for (byte mode = 0; mode < 8; mode++)
        {
            Passes([mode]);
            Passes([mode, 0xFF, 0x28, 0xC0, 0x80, 0x0A, 0x00, 0xED, 0xA0, 0x80, 0x0A]);
        }
    }

    // The densest input of each mode, as long as one may be.
    [Theory]
    [InlineData(0, "", "a=1;max-age=9\n")]
    [InlineData(0, "a=1;", ";")]
    [InlineData(0, "@http://", "a.")]
    [InlineData(0, "@https://a.example/", "/")]
    [InlineData(1, "Vary: ", "a,")]
    [InlineData(1, "Cache-Control: ", "no-cache,")]
    [InlineData(1, "Strict-Transport-Security: ", ";")]
    [InlineData(1, "", "A:\n")]
    [InlineData(2, "Access-Control-Expose-Headers: ", "a,")]
    [InlineData(2, "Content-Type: ", "a/b,")]
    [InlineData(2, "Content-Type: a/b", ";x=\"")]
    [InlineData(3, "\u0001", "a\r\n")]
    [InlineData(3, "\u0001HTTP/1.1 100 \n\n", "HTTP/1.1 100 \n\n")]
    [InlineData(3, "\u0001", "a")]
    [InlineData(4, "deflate\n", "\u0001")]
    [InlineData(4, "br,br,br,br,br\n", "a")]
    [InlineData(4, "", "br,")]
    [InlineData(5, "Content-Security-Policy: trusted-types ", "a ")]
    [InlineData(5, "Content-Security-Policy: ", "trusted-types a,")]
    [InlineData(5, "Content-Security-Policy: frame-ancestors ", "* ")]
    [InlineData(5, "A: ", "fullscreen;")]
    [InlineData(6, "x\n", "<meta charset>")]
    [InlineData(6, "gb18030\n", "\u0081")]
    [InlineData(6, "iso-2022-jp\n", "\u001b$B")]
    [InlineData(7, "http://", "a.")]
    [InlineData(7, "", "%")]
    [InlineData(7, "", "a.b/ \n")]
    [InlineData(7, "http://", ":")]
    [InlineData(7, "http://a/", "../")]
    public void The_peak_inputs_pass_within_the_budgets(int mode, string prefix, string unit)
    {
        var text = new StringBuilder(prefix);
        while (text.Length < WebHeadersTarget.MaxInputBytes - 1 - unit.Length)
            text.Append(unit);
        Passes([(byte)mode, .. Encoding.Latin1.GetBytes(text.ToString())]);
    }

    private static void Passes(byte[] input)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("web-headers")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
    }
}

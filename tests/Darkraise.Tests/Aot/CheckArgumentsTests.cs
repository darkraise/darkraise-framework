using Darkraise.AotTests;

namespace Darkraise.Tests.Aot;

public sealed class CheckArgumentsTests
{
    [Fact]
    public void Every_option_parses()
    {
        CheckArguments empty = CheckArguments.Parse([])!;
        Assert.Empty(empty.Modules);
        Assert.Null(empty.Expect);
        Assert.Null(empty.ResultsPath);
        Assert.Equal(0, empty.MinimumExpectedChecks);

        Assert.Equal(["IO", "Imaging/Pixels"], CheckArguments.Parse(["--module", "IO", "--module", "Imaging/Pixels"])!.Modules);

        (string Value, ExpectedWidths Widths, string Text)[] expects =
        [
            ("none", new(false, false), "none"),
            ("v128", new(true, false), "v128"),
            ("v256", new(false, true), "v256"),
            ("v128,v256", new(true, true), "v128,v256"),
            ("v256,v128", new(true, true), "v128,v256"),
            ("v128,v256,v512", new(true, true, true), "v128,v256,v512"),
            ("v512,v128", new(true, false, true), "v128,v512"),
        ];
        foreach ((string value, ExpectedWidths widths, string text) in expects)
        {
            ExpectedWidths expected = CheckArguments.Parse(["--expect", value])!.Expect!.Value;
            Assert.Equal(widths, expected);
            Assert.Equal(text, expected.ToString());
        }

        Assert.Equal("out/a.trx", CheckArguments.Parse(["--results", "out/a.trx"])!.ResultsPath);
        Assert.Equal(41, CheckArguments.Parse(["--minimum-expected-checks", "41"])!.MinimumExpectedChecks);
    }

    public static TheoryData<string[]> UsageErrors() =>
        new(
            ["--verbose"],
            ["IO"],
            ["--module"],
            ["--expect"],
            ["--expect", "v64"],
            ["--expect", "v512,v512"],
            ["--expect", "v128,v128"],
            ["--expect", ""],
            ["--expect", "none", "--expect", "v128"],
            ["--results", "a", "--results", "b"],
            ["--minimum-expected-checks", "-1"],
            ["--minimum-expected-checks", "x"],
            ["--minimum-expected-checks", "1", "--minimum-expected-checks", "2"]
        );

    [Theory]
    [MemberData(nameof(UsageErrors))]
    public void A_usage_error_returns_null(string[] arguments) => Assert.Null(CheckArguments.Parse(arguments));
}

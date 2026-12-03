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

        (string Value, bool V128, bool V256, string Text)[] expects =
        [
            ("none", false, false, "none"),
            ("v128", true, false, "v128"),
            ("v256", false, true, "v256"),
            ("v128,v256", true, true, "v128,v256"),
            ("v256,v128", true, true, "v128,v256"),
        ];
        foreach ((string value, bool v128, bool v256, string text) in expects)
        {
            ExpectedWidths expected = CheckArguments.Parse(["--expect", value])!.Expect!.Value;
            Assert.Equal(new ExpectedWidths(v128, v256), expected);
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
            ["--expect", "v512"],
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

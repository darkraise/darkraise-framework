using Darkraise.Data.AotTests;
using Xunit;

namespace Darkraise.Tests.Data.Aot;

public sealed class SuiteArgumentsTests
{
    internal static readonly string[][] Refused =
    [
        ["--bogus"],
        ["extra"],
        ["--results"],
        ["--minimum-expected-tests"],
        ["--minimum-expected-tests", "-1"],
        ["--minimum-expected-tests", "x"],
        ["--minimum-expected-tests", "1.5"],
        ["--results", "a", "--results", "b"],
        ["--minimum-expected-tests", "1", "--minimum-expected-tests", "2"],
    ];

    [Fact]
    public void The_two_options_are_parsed_and_anything_else_is_refused()
    {
        Assert.Equal(new SuiteArguments(null, 0), SuiteArguments.Parse([]));
        Assert.Equal(
            new SuiteArguments("r.trx", 4),
            SuiteArguments.Parse(["--results", "r.trx", "--minimum-expected-tests", "4"])
        );
        Assert.Equal(
            new SuiteArguments("r.trx", 4),
            SuiteArguments.Parse(["--minimum-expected-tests", "4", "--results", "r.trx"])
        );
        Assert.Equal(new SuiteArguments(null, 0), SuiteArguments.Parse(["--minimum-expected-tests", "0"]));
        foreach (string[] arguments in Refused)
            Assert.True(SuiteArguments.Parse(arguments) is null, string.Join(' ', arguments));
    }
}

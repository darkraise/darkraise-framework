using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class CommandLineTests
{
    [Fact]
    public void Every_option_parses()
    {
        string[] args =
        [
            "--filter",
            "first",
            "--filter",
            "second",
            "--trait",
            "Kind=fast",
            "--not-trait",
            "Area=io",
            "--list",
            "--workers",
            "3",
            "--timeout",
            "7",
            "--results",
            "r.trx",
            "--junit",
            "j.xml",
            "--journal",
            "l.txt",
            "--minimum-expected-tests",
            "4",
            "--verbose",
            "--help",
        ];

        Assert.True(CommandLine.TryParse(args, out CommandLineOptions? options, out string? problem), problem);
        Assert.Equal(["first", "second"], options.Filters);
        Assert.Equal([new("Kind", "fast")], options.Traits);
        Assert.Equal([new("Area", "io")], options.NotTraits);
        Assert.True(options.List);
        Assert.Equal(3, options.Workers);
        Assert.Equal(7, options.TimeoutSeconds);
        Assert.Equal("r.trx", options.ResultsPath);
        Assert.Equal("j.xml", options.JUnitPath);
        Assert.Equal("l.txt", options.JournalPath);
        Assert.Equal(4, options.MinimumExpectedTests);
        Assert.True(options.Verbose);
        Assert.True(options.Help);
        Assert.Null(options.ReportFrom);

        Assert.True(
            CommandLine.TryParse(["--report-from", "j", "--results", "r", "--junit", "u"], out options, out problem),
            problem
        );
        Assert.Equal(("j", "r", "u"), (options.ReportFrom, options.ResultsPath, options.JUnitPath));
    }

    [Theory]
    [InlineData("--nope", "--nope")]
    [InlineData("--workers 0", "--workers")]
    [InlineData("--workers x", "--workers")]
    [InlineData("--timeout -1", "--timeout")]
    [InlineData("--timeout 4294968", "--timeout")]
    [InlineData("--minimum-expected-tests abc", "--minimum-expected-tests")]
    [InlineData("--minimum-expected-tests -1", "--minimum-expected-tests")]
    [InlineData("--trait novalue", "--trait")]
    [InlineData("--trait =v", "--trait")]
    [InlineData("--filter", "--filter")]
    [InlineData("--report-from j --filter a", "--filter")]
    [InlineData("--report-from j --list", "--list")]
    public void Bad_arguments_are_usage_errors(string args, string option)
    {
        Assert.False(CommandLine.TryParse(args.Split(' '), out CommandLineOptions? options, out string? problem));
        Assert.Null(options);
        Assert.Contains(option, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1/1", 1, 1)]
    [InlineData("3/8", 3, 8)]
    [InlineData("64/64", 64, 64)]
    [InlineData("0/2", 0, 0)]
    [InlineData("3/2", 0, 0)]
    [InlineData("1/65", 0, 0)]
    [InlineData("a/b", 0, 0)]
    [InlineData("1", 0, 0)]
    public void Shard_values_are_checked(string value, int index, int count)
    {
        bool parsed = CommandLine.TryParse(["--shard", value], out CommandLineOptions? options, out string? problem);

        if (index > 0)
        {
            Assert.True(parsed, problem);
            Assert.Equal((index, count), options!.Shard);
        }
        else
        {
            Assert.False(parsed);
            Assert.Equal($"--shard needs I/N with 1 <= I <= N <= 64, not {value}", problem);
        }
    }
}

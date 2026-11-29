using System.Xml.Linq;
using Darkraise.AotTests;

namespace Darkraise.Tests.Aot;

public sealed class CheckHostTests : IDisposable
{
    private static readonly Check Passes = new("Fake/A", "passes", _ => { });
    private static readonly Check Fails = new("Fake/A", "fails", c => c.Require(false, "wrong\nsecond line"));
    private static readonly Check Throws = new("Fake/B", "throws", _ => throw new InvalidOperationException("boom"));
    private static readonly Check[] Fakes = [Passes, Fails, Throws];
    private static readonly Platform Linux = new("linux-x64", true, false, []);

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "darkraise-aot-tests-" + Guid.NewGuid().ToString("N"));

    public CheckHostTests() => Directory.CreateDirectory(_temp);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public void A_usage_error_exits_2_and_runs_nothing()
    {
        string results = Path.Combine(_temp, "r.trx");

        (int exit, string output, string error) = Run(["--expect", "v512", "--results", results], Fakes);

        Assert.Equal(2, exit);
        Assert.Equal(CheckArguments.Usage + "\n", error);
        Assert.Empty(output);
        Assert.False(File.Exists(results));
    }

    [Fact]
    public void A_run_prints_every_result_and_fails_on_one_failure()
    {
        (int exit, string output, string error) = Run([], Fakes);

        Assert.Equal(1, exit);
        Assert.Equal(
            "darkraise-aot: linux-x64, Vector128+ Vector256-, 3 checks\n"
                + "pass Fake/A passes 0.25 s\n"
                + "FAIL Fake/A fails 0.25 s\n"
                + "  wrong\n"
                + "  second line\n"
                + "FAIL Fake/B throws 0.25 s\n"
                + "  InvalidOperationException: boom\n"
                + "result: 1 passed, 2 failed\n",
            output
        );
        Assert.Equal("start Fake/A passes\nstart Fake/A fails\nstart Fake/B throws\n", error);

        (int passExit, string passOutput, _) = Run([], [Passes]);
        Assert.Equal(0, passExit);
        Assert.Equal("result: 1 passed, 0 failed", LastLine(passOutput));
    }

    [Fact]
    public void Module_selects_by_prefix_and_the_minimum_counts_what_ran()
    {
        (_, string output, string error) = Run(["--module", "Fake/B"], Fakes);
        Assert.EndsWith(", 1 checks", output.Split('\n')[0], StringComparison.Ordinal);
        Assert.Equal("start Fake/B throws\n", error);

        (_, string prefix, _) = Run(["--module", "Fake"], Fakes);
        Assert.EndsWith(", 3 checks", prefix.Split('\n')[0], StringComparison.Ordinal);
        (_, string inner, _) = Run(["--module", "ake"], Fakes);
        Assert.EndsWith(", 0 checks", inner.Split('\n')[0], StringComparison.Ordinal);

        Check[] passing = [Passes, new("Fake/A", "also passes", _ => { })];

        (int below, string belowOutput, _) = Run(["--module", "Fake/A", "--minimum-expected-checks", "3"], passing);
        Assert.Equal(1, below);
        Assert.Equal("ran 2 checks, expected at least 3", LastLine(belowOutput));

        (int met, string metOutput, _) = Run(["--module", "Fake/A", "--minimum-expected-checks", "2"], passing);
        Assert.Equal(0, met);
        Assert.DoesNotContain("\nran ", metOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void Expect_fails_before_any_check_when_the_widths_differ()
    {
        (int exit, string output, string error) = Run(["--expect", "v128,v256"], Fakes);

        Assert.Equal(1, exit);
        Assert.Equal("darkraise-aot: expected widths v128,v256, found v128\n", error);
        Assert.Equal("darkraise-aot: linux-x64, Vector128+ Vector256-, 3 checks\n", output);

        (_, string matched, string matchedError) = Run(["--expect", "v128"], Fakes);
        Assert.Contains("pass Fake/A passes", matched, StringComparison.Ordinal);
        Assert.StartsWith("start Fake/A passes\n", matchedError, StringComparison.Ordinal);
    }

    [Fact]
    public void The_results_file_is_the_fixture()
    {
        string results = Path.Combine(_temp, "sub", "aot.trx");

        Run(["--results", results], Fakes);

        string fixture = Path.Combine(RepositoryRoot(), "tools", "tests", "fixtures", "trx", "aot.trx");
        Assert.True(XNode.DeepEquals(XDocument.Load(fixture), XDocument.Load(results)), File.ReadAllText(results));
        Assert.False(File.Exists(results + ".tmp"));
    }

    [Fact]
    public void The_results_file_is_rewritten_after_every_check_and_a_later_failure_exits_1()
    {
        string directory = Path.Combine(_temp, "out");
        string results = Path.Combine(directory, "aot.trx");
        int seen = -1;
        Check reads = new("Fake/C", "reads", _ => seen = XDocument.Load(results).Descendants().Count(IsResult));
        Check breaks = new(
            "Fake/C",
            "breaks",
            _ =>
            {
                Directory.Delete(directory, recursive: true);
                File.WriteAllText(directory, "x");
            }
        );

        (int exit, string output, string error) = Run(["--results", results], [Passes, reads, breaks, Passes]);

        Assert.Equal(1, seen);
        Assert.Equal(1, exit);
        Assert.Single(error.Split('\n'), line => line.StartsWith("darkraise-aot: cannot write ", StringComparison.Ordinal));
        Assert.Equal("result: 4 passed, 0 failed", LastLine(output));
    }

    private static bool IsResult(XElement element) => element.Name.LocalName == "UnitTestResult";

    [Fact]
    public void An_unwritable_results_path_exits_1_before_any_check()
    {
        string file = Path.Combine(_temp, "file");
        File.WriteAllText(file, "x");

        (int exit, string output, string error) = Run(["--results", Path.Combine(file, "aot.trx")], Fakes);

        Assert.Equal(1, exit);
        Assert.Empty(output);
        string[] lines = error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines);
        Assert.StartsWith("darkraise-aot: cannot write ", lines[0], StringComparison.Ordinal);
    }

    private static (int Exit, string Output, string Error) Run(string[] arguments, IReadOnlyList<Check> checks)
    {
        DateTimeOffset origin = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        int readings = 0;
        using StringWriter output = new();
        using StringWriter error = new();
        int exit = CheckHost.Run(arguments, checks, Linux, output, error, () => origin.AddSeconds(0.25 * readings++));
        return (exit, output.ToString(), error.ToString());
    }

    private static string LastLine(string text) => text.TrimEnd('\n').Split('\n')[^1];

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}

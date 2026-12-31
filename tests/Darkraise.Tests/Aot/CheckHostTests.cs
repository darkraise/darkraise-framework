using System.Xml.Linq;
using Darkraise.AotTests;
using Darkraise.Testing.Running;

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

        (int exit, string output, string error) = Run(["--expect", "v64", "--results", results], Fakes);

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

        Platform wide = new("linux-x64", true, true, [new("Avx2", true), new("Avx512BW", true)]);
        Assert.Equal(new ExpectedWidths(true, true, true), wide.Widths);
        Assert.Equal(new ExpectedWidths(true, true), (wide with { Isa = [new("Avx512BW", false)] }).Widths);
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
    public void A_journal_line_follows_every_check_and_the_results_file_is_written_once()
    {
        string results = Path.Combine(_temp, "out", "aot.trx");
        string? journal = null;
        bool resultsExisted = true;
        Check reads = new(
            "Fake/C",
            "reads",
            _ =>
            {
                journal = ReadShared(results + ".journal");
                resultsExisted = File.Exists(results);
            }
        );

        (int exit, _, _) = Run(["--results", results], [Passes, Fails, reads]);

        Assert.NotNull(journal);
        Assert.EndsWith("\n", journal, StringComparison.Ordinal);
        string[][] ends =
        [
            .. journal
                .Split('\n')
                .Where(line => line.StartsWith("end\t", StringComparison.Ordinal))
                .Select(line => line.Split('\t')),
        ];
        Assert.Equal(2, ends.Length);
        Assert.Equal(["end", "Fake/A passes", "Passed"], ends[0][..3]);
        Assert.Equal(["end", "Fake/A fails", "Failed"], ends[1][..3]);
        Assert.All(ends, fields => Assert.Equal(6, fields.Length));
        Assert.False(resultsExisted);
        Assert.Equal(1, exit);
        Assert.Equal(3, XDocument.Load(results).Descendants().Count(IsResult));
    }

    [Fact]
    public async Task A_torn_run_rebuilds_through_a_framework_host()
    {
        string results = Path.Combine(_temp, "aot.trx");
        string torn = Path.Combine(_temp, "torn.journal");
        string rebuilt = Path.Combine(_temp, "rebuilt.trx");
        Check copies = new("Fake/C", "copies", _ => File.WriteAllText(torn, ReadShared(results + ".journal")));
        Check later = new("Fake/C", "later", _ => { });

        Run(["--results", results], [Passes, copies, later]);
        Assert.Equal("start\tFake/C copies", File.ReadAllText(torn).TrimEnd('\n').Split('\n')[^1]);

        using StringWriter output = new();
        using StringWriter error = new();
        int code = await TestHost.RunAsync(
            ["--report-from", torn, "--results", rebuilt],
            [],
            output,
            error,
            TimeProvider.System,
            CancellationToken.None
        );

        Assert.Equal(1, code);
        Dictionary<string, string> outcomes = XDocument
            .Load(rebuilt)
            .Descendants()
            .Where(IsResult)
            .ToDictionary(r => (string)r.Attribute("testName")!, r => (string)r.Attribute("outcome")!);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Fake/A passes"] = "Passed",
                ["Fake/C copies"] = "Failed",
                ["Fake/C later"] = "NotExecuted",
            },
            outcomes
        );
    }

    [Fact]
    public void A_cancelled_run_returns_1_with_the_later_checks_not_run()
    {
        using CancellationTokenSource cancel = new();
        bool laterRan = false;
        Check cancels = new("Fake/D", "cancels", _ => cancel.Cancel());
        Check later = new("Fake/D", "later", _ => laterRan = true);

        (int exit, string output, _) = Run([], [Passes, cancels, later], cancel.Token);

        Assert.Equal(1, exit);
        Assert.False(laterRan);
        Assert.Equal("result: 2 passed, 0 failed, 1 not run", LastLine(output));
    }

    [Fact]
    public void The_app_registers_no_signal_handler()
    {
        string app = Path.Combine(RepositoryRoot(), "tests", "Darkraise.AotTests");
        string[] sources =
        [
            .. Directory
                .EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
                .Where(f => Path.GetRelativePath(app, f).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj")),
        ];

        Assert.NotEmpty(sources);
        Assert.DoesNotContain(
            sources,
            f => File.ReadAllText(f) is var text && (text.Contains("PosixSignalRegistration") || text.Contains("CancelKeyPress"))
        );
    }

    private static string ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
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

    private static (int Exit, string Output, string Error) Run(
        string[] arguments,
        IReadOnlyList<Check> checks,
        CancellationToken cancellationToken = default
    )
    {
        DateTimeOffset origin = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        int readings = 0;
        using StringWriter output = new();
        using StringWriter error = new();
        int exit = CheckHost.Run(
            arguments,
            checks,
            Linux,
            output,
            error,
            () => origin.AddSeconds(0.25 * readings++),
            cancellationToken
        );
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

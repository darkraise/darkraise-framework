using System.Xml.Linq;
using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class TestHostTests : IDisposable
{
    // Spec 3.1: only the two-argument overload listens for SIGINT and SIGTERM; the six-argument one is for embedding.
    [Fact]
    public void Only_the_two_argument_overload_listens_for_signals()
    {
        string[] lines = File.ReadAllLines(
            Path.Combine(Census.CallSiteCensus.RepositoryRoot(), "src", "Darkraise.Testing", "Running", "TestHost.cs")
        );
        int start = Array.FindIndex(
            lines,
            line => line.Contains("RunAsync(string[] args, IReadOnlyList<TestCase> cases)", StringComparison.Ordinal)
        );
        Assert.True(start >= 0, "TestHost.cs has no two-argument RunAsync");
        int end = Array.FindIndex(
            lines,
            start + 1,
            line => line.TrimStart().StartsWith("public static", StringComparison.Ordinal)
        );
        int[] listening =
        [
            .. Enumerable
                .Range(0, lines.Length)
                .Where(i =>
                    System.Text.RegularExpressions.Regex.IsMatch(
                        lines[i],
                        @"PosixSignalRegistration|Console\.CancelKeyPress|ProcessExit|Environment\.Exit"
                    )
                ),
        ];

        Assert.Equal(2, listening.Count(i => lines[i].Contains("PosixSignalRegistration.Create", StringComparison.Ordinal)));
        Assert.All(listening, i => Assert.InRange(i, start, end));
    }

    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private static readonly string[] Options =
    [
        "--filter",
        "--trait",
        "--not-trait",
        "--list",
        "--workers",
        "--timeout",
        "--results",
        "--junit",
        "--journal",
        "--report-from",
        "--minimum-expected-tests",
        "--verbose",
        "--help",
    ];

    private readonly string root = Path.Combine(Path.GetTempPath(), "darkraise-host-tests-" + Guid.NewGuid().ToString("N"));
    private int bodies;

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task An_unknown_option_exits_2_and_runs_nothing()
    {
        (int code, _, string error) = await HostAsync(["--nope"]);

        Assert.Equal(2, code);
        Assert.StartsWith("darkraise-testing: ", error);
        Assert.Contains(CommandLine.Usage, error, StringComparison.Ordinal);
        Assert.Equal(0, bodies);
    }

    [Fact]
    public async Task Filters_select_by_substring_and_any_match()
    {
        (int code, string output, _) = await HostAsync(["--list", "--filter", "A.o", "--filter", "three"]);
        (int wrongCase, _, _) = await HostAsync(["--list", "--filter", "a.o"]);

        Assert.Equal(0, code);
        Assert.Equal("ns.A.one\nns.B.three\n", output);
        Assert.Equal(3, wrongCase);
        Assert.Equal(0, bodies);
    }

    [Theory]
    [InlineData("--trait Kind=fast", "ns.A.one ns.B.three", 0)]
    [InlineData("--trait Kind=fast --trait Area=io", "ns.A.one ns.A.two ns.B.three", 0)]
    [InlineData("--not-trait Kind=slow", "ns.A.one ns.B.three ns.B.four", 0)]
    [InlineData("--trait Kind=fast --not-trait Kind=fast", "", 3)]
    [InlineData("--filter ns.A --trait Kind=slow", "ns.A.two", 0)]
    public async Task Traits_include_and_exclude(string args, string ids, int expectedCode)
    {
        (int code, string output, _) = await HostAsync(("--list " + args).Split(' '));

        Assert.Equal(expectedCode, code);
        Assert.Equal(string.Concat(ids.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(id => id + "\n")), output);
    }

    [Fact]
    public async Task The_list_is_the_same_on_two_runs()
    {
        (_, string first, _) = await HostAsync(["--list"]);
        (_, string second, _) = await HostAsync(["--list"]);

        Assert.Equal("ns.A.one\nns.A.two\nns.B.three\nns.B.four\n", first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task No_selection_exits_3_and_names_the_filter()
    {
        (int code, _, string error) = await HostAsync(["--filter", "zzz", "--trait", "Kind=none"]);

        Assert.Equal(3, code);
        Assert.Contains(
            "darkraise-testing: no test was selected (--filter zzz --trait Kind=none)\n",
            error,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Too_few_tests_exit_3()
    {
        (int code, string output, _) = await HostAsync(["--filter", "ns.A", "--minimum-expected-tests", "3"]);

        Assert.Equal(3, code);
        Assert.Contains("ran 2 tests, expected at least 3\n", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a failure beats an unwritable report", 1)]
    [InlineData("an early end beats a failure", 4)]
    [InlineData("an unwritable report beats too few tests", 5)]
    [InlineData("too few tests", 3)]
    [InlineData("all passed", 0)]
    public async Task Exit_codes_follow_the_table_order(string scenario, int expected)
    {
        using CancellationTokenSource cancellation = new();
        TestCase[] cancelling =
        [
            new()
            {
                Id = "cancels",
                Body = _ =>
                {
                    cancellation.Cancel();
                    throw new TestFailedException("boom");
                },
            },
            new() { Id = "later", Body = _ => ValueTask.CompletedTask },
        ];
        (int code, _, _) = scenario switch
        {
            "a failure beats an unwritable report" => await HostAsync(["--results", Unwritable()]),
            "an early end beats a failure" => await HostAsync(["--workers", "1"], cancelling, token: cancellation.Token),
            "an unwritable report beats too few tests" => await HostAsync([
                "--filter",
                "ns.A",
                "--results",
                Unwritable(),
                "--minimum-expected-tests",
                "99",
            ]),
            "too few tests" => await HostAsync(["--filter", "ns.A", "--minimum-expected-tests", "99"]),
            _ => await HostAsync(["--filter", "ns.A"]),
        };

        Assert.Equal(expected, code);
    }

    [Fact]
    public async Task Skips_do_not_fail_a_run()
    {
        (int code, string output, _) = await HostAsync(["--filter", "ns.A", "--filter", "four"]);

        Assert.Equal(0, code);
        Assert.Contains("skip ns.B.four: off\n", output, StringComparison.Ordinal);
        Assert.Contains("result: 2 passed, 0 failed, 1 skipped\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_timeout_option_sets_the_default_limit()
    {
        (int code, string output) defaultLimit = await TimedAsync([], TimeSpan.FromSeconds(600));
        (int code, string output) fiveSeconds = await TimedAsync(["--timeout", "5"], TimeSpan.FromSeconds(5));

        ManualClock clock = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cancellation = new();
        Task<int> unlimited = TestHost.RunAsync(
            ["--timeout", "0"],
            [Waiting(entered)],
            new StringWriter(),
            new StringWriter(),
            clock,
            cancellation.Token
        );
        await entered.Task.WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(100_000));
        await Task.Delay(100);
        bool stillRunning = !unlimited.IsCompleted;
        await cancellation.CancelAsync();
        int cancelledCode = await unlimited.WaitAsync(RunProbe.Limit);

        Assert.Equal(1, defaultLimit.code);
        Assert.Contains("  timed out after 600 s\n", defaultLimit.output, StringComparison.Ordinal);
        Assert.Equal(1, fiveSeconds.code);
        Assert.Contains("  timed out after 5 s\n", fiveSeconds.output, StringComparison.Ordinal);
        Assert.True(stillRunning);
        Assert.Equal(4, cancelledCode);
    }

    [Fact]
    public async Task A_duplicate_id_exits_1_before_any_test()
    {
        (int code, _, string error) = await HostAsync([], [Counted("x"), Counted("x")]);

        Assert.Equal(1, code);
        Assert.Contains("darkraise-testing: duplicate test id: x\n", error, StringComparison.Ordinal);
        Assert.Equal(0, bodies);
    }

    [Fact]
    public async Task Report_from_rebuilds_a_finished_run()
    {
        string journal = Path.Combine(root, "run.journal");
        string trx = Path.Combine(root, "run.trx");
        string rebuilt = Path.Combine(root, "rebuilt.trx");
        string junit = Path.Combine(root, "rebuilt.xml");
        (int runCode, _, _) = await HostAsync(["--journal", journal, "--results", trx]);
        int bodiesAfterRun = bodies;

        (int code, _, _) = await HostAsync(["--report-from", journal, "--results", rebuilt, "--junit", junit]);
        int bodiesAfterReport = bodies;

        string passingJournal = Path.Combine(root, "passing.journal");
        await HostAsync(["--filter", "ns.A", "--journal", passingJournal]);
        (int passingCode, _, _) = await HostAsync(["--report-from", passingJournal]);

        Assert.Equal(1, runCode);
        Assert.Equal(1, code);
        Assert.Equal(bodiesAfterRun, bodiesAfterReport);
        Assert.Equal(TrxShape(trx), TrxShape(rebuilt));
        Assert.True(File.Exists(junit));
        Assert.Equal(0, passingCode);
    }

    [Fact]
    public async Task Report_from_fails_an_unfinished_run()
    {
        string journal = Path.Combine(root, "run.journal");
        string trx = Path.Combine(root, "rebuilt.trx");
        await HostAsync(["--workers", "1", "--journal", journal]);
        string text = File.ReadAllText(journal);
        const string Start = "start\tns.A.two\n";
        File.WriteAllText(journal, text[..(text.IndexOf(Start, StringComparison.Ordinal) + Start.Length)]);

        (int code, _, _) = await HostAsync(["--report-from", journal, "--results", trx]);
        (int missingCode, _, string missingError) = await HostAsync(["--report-from", Path.Combine(root, "missing.journal")]);

        Assert.Equal(1, code);
        Assert.Equal(
            [
                ("ns.A.one", "Passed", null),
                ("ns.A.two", "Failed", "the process ended while this test was running"),
                ("ns.B.three", "NotExecuted", "the process ended before this test started"),
                ("ns.B.four", "NotExecuted", "the process ended before this test started"),
            ],
            TrxShape(trx)
        );
        Assert.Equal(5, missingCode);
        Assert.StartsWith("darkraise-testing: cannot read ", missingError);
    }

    [Fact]
    public async Task Help_prints_the_usage_and_exits_0()
    {
        (int code, string output, _) = await HostAsync(["--help"]);

        Assert.Equal(0, code);
        Assert.All(Options, option => Assert.Contains(option + " ", output, StringComparison.Ordinal));
    }

    private TestCase[] Cases() =>
        [
            Counted("ns.A.one", traits: [new("Kind", "fast")]),
            Counted("ns.A.two", traits: [new("Kind", "slow"), new("Area", "io")]),
            Counted("ns.B.three", fails: true, traits: [new("Kind", "fast")]),
            new()
            {
                Id = "ns.B.four",
                Skip = "off",
                Body = _ =>
                {
                    Interlocked.Increment(ref bodies);
                    return ValueTask.CompletedTask;
                },
            },
        ];

    private TestCase Counted(string id, bool fails = false, IReadOnlyList<KeyValuePair<string, string>>? traits = null) =>
        new()
        {
            Id = id,
            Traits = traits ?? [],
            Body = _ =>
            {
                Interlocked.Increment(ref bodies);
                return fails ? throw new TestFailedException("boom") : ValueTask.CompletedTask;
            },
        };

    [Theory]
    [InlineData("--journal", "--results")]
    [InlineData("--journal", "--junit")]
    [InlineData("--results", "--junit")]
    [InlineData("--report-from", "--results")]
    [InlineData("--report-from", "--junit")]
    public async Task Colliding_paths_are_rejected_before_writing(string first, string second)
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "shared");
        const string header = "darkraise-journal\t1\t0\n";
        File.WriteAllText(file, header);
        (int code, _, _) = await HostAsync([first, file, second, Path.Combine(root, ".", "shared")]);
        Assert.Equal(2, code);
        Assert.Equal(0, bodies);
        Assert.Equal(header, File.ReadAllText(file));
    }

    [Fact]
    public async Task A_cancelled_run_with_explicit_not_run_events_cannot_replay_as_success()
    {
        string journal = Path.Combine(root, "cancelled");
        (int code, _, _) = await HostAsync(["--journal", journal], token: new CancellationToken(true));
        Assert.Equal(4, code);
        (int replay, _, _) = await HostAsync(["--report-from", journal]);
        Assert.Equal(1, replay);
    }

    [Fact]
    public async Task Writing_a_report_preserves_an_unrelated_temporary_file()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "results.trx");
        File.WriteAllText(path + ".tmp", "unrelated");
        (int code, _, _) = await HostAsync(["--results", path, "--filter", "ns.A"]);
        Assert.Equal(0, code);
        Assert.Equal("unrelated", File.ReadAllText(path + ".tmp"));
    }

    private async Task<(int Code, string Output, string Error)> HostAsync(
        string[] args,
        IReadOnlyList<TestCase>? cases = null,
        CancellationToken token = default
    )
    {
        StringWriter output = new();
        StringWriter error = new();
        int code = await TestHost
            .RunAsync(args, cases ?? Cases(), output, error, TimeProvider.System, token)
            .WaitAsync(RunProbe.Limit, CancellationToken.None);
        return (code, output.ToString(), error.ToString());
    }

    private static async Task<(int Code, string Output)> TimedAsync(string[] args, TimeSpan advance)
    {
        ManualClock clock = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StringWriter output = new();
        Task<int> run = TestHost.RunAsync(args, [Waiting(entered)], output, new StringWriter(), clock, default);
        await entered.Task.WaitAsync(RunProbe.Limit);
        clock.Advance(advance);
        int code = await run.WaitAsync(RunProbe.Limit);
        return (code, output.ToString());
    }

    private static TestCase Waiting(TaskCompletionSource entered) =>
        new()
        {
            Id = "waits",
            Body = async context =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
            },
        };

    private string Unwritable()
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "a-file");
        File.WriteAllText(file, "x");
        return Path.Combine(file, "run.trx");
    }

    private static (string? Name, string? Outcome, string? Message)[] TrxShape(string path) =>
        [
            .. XDocument
                .Load(path)
                .Descendants(Trx + "UnitTestResult")
                .Select(result =>
                    (
                        (string?)result.Attribute("testName"),
                        (string?)result.Attribute("outcome"),
                        result.Element(Trx + "Output")?.Element(Trx + "ErrorInfo")?.Element(Trx + "Message")?.Value
                    )
                ),
        ];
}

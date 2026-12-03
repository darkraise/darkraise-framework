using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Data.AotTests;
using Darkraise.Data.Testing;
using Darkraise.Tests.Data.Behaviour;
using Xunit;

namespace Darkraise.Tests.Data.Aot;

// Acceptance tests A1 to A8, A17 and A18 of the data-aot-test-app spec (the tools-side statements are in
// tools/tests/test_data_aot_test_app_acceptance.py), written from the spec's text. The expected outcomes are literals
// here. The host is driven through SuiteHost.RunAsync, the seam the spec gives it (its tests pass an announcement,
// fake behaviour tests, a short limit and the writers).
public sealed partial class DataAotTestAppAcceptanceTests
{
    private static readonly DatabaseServer Postgres = new("postgres-18", "postgres", "18", "127.0.0.1", 1, "u", "p", "d");
    private static readonly DatabaseServer MySql = new("mysql-8.4", "mysql", "8.4", "127.0.0.1", 2, "u", "p", "d");
    private static readonly DatabaseServer SqlServer = new("sqlserver-2022", "sqlserver", "2022", "127.0.0.1", 3, "u", "p", "d");
    private static readonly TimeSpan ShortLimit = TimeSpan.FromMilliseconds(300);
    private const string Seconds = @"\d+\.\d\d";

    private sealed record HostRun(int Exit, string[] Out, string[] Error);

    private static string[] Lines(string text) =>
        [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    private static async Task<HostRun> RunHostAsync(
        string[] arguments,
        DatabaseAnnouncement announcement,
        BehaviourTest[] tests,
        TimeSpan? limit = null,
        Func<DateTimeOffset>? clock = null
    )
    {
        using StringWriter output = new() { NewLine = "\n" };
        using StringWriter error = new() { NewLine = "\n" };
        int exit = await SuiteHost.RunAsync(
            arguments,
            announcement,
            tests,
            [],
            limit ?? ShortLimit,
            output,
            error,
            clock ?? (() => DateTimeOffset.UtcNow),
            TestContext.Current.CancellationToken
        );
        return new HostRun(exit, Lines(output.ToString()), Lines(error.ToString()));
    }

    private static BehaviourTest Recording(List<string> ran, string name, params string[] providers) =>
        new(
            name,
            (server, _) =>
            {
                lock (ran)
                    ran.Add($"{name}({server.Id})");
                return Task.CompletedTask;
            },
            providers
        );

    private static string TemporaryDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "aot-acceptance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Darkraise Framework.slnx")))
                return directory.FullName;
        }
        throw new InvalidOperationException("the repository root was not found above " + AppContext.BaseDirectory);
    }

    private static int ResultCount(string path) =>
        XDocument.Load(path).Descendants().Count(element => element.Name.LocalName == "UnitTestResult");

    // A1

    [Fact]
    public async Task A1_three_usable_servers_run_the_one_test_against_each_in_the_files_order()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [Postgres, MySql, SqlServer], []),
            [Recording(ran, "Works")]
        );

        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Error);
        Assert.Equal(6, run.Out.Length);
        Assert.Equal("darkraise-data-tests: tests 1, servers 3", run.Out[0]);
        Assert.Matches($"^pass Announcement_is_usable {Seconds} s$", run.Out[1]);
        Assert.Matches($"^pass Works\\(postgres-18\\) {Seconds} s$", run.Out[2]);
        Assert.Matches($"^pass Works\\(mysql-8\\.4\\) {Seconds} s$", run.Out[3]);
        Assert.Matches($"^pass Works\\(sqlserver-2022\\) {Seconds} s$", run.Out[4]);
        Assert.Equal("result: 4 passed, 0 failed, 0 skipped", run.Out[5]);
        Assert.Equal(["Works(postgres-18)", "Works(mysql-8.4)", "Works(sqlserver-2022)"], ran);
    }

    [Fact]
    public async Task A1_the_servers_are_run_in_the_order_of_the_file_whatever_it_is()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [SqlServer, Postgres, MySql], []),
            [Recording(ran, "Works")]
        );

        Assert.Equal(0, run.Exit);
        Assert.Equal(["Works(sqlserver-2022)", "Works(postgres-18)", "Works(mysql-8.4)"], ran);
    }

    [Fact]
    public async Task A1_a_test_that_applies_to_one_provider_runs_only_against_servers_of_that_provider()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [Postgres, MySql, SqlServer], []),
            [Recording(ran, "Everywhere"), Recording(ran, "Only_mysql", "mysql")]
        );

        Assert.Equal(0, run.Exit);
        Assert.Equal("darkraise-data-tests: tests 2, servers 3", run.Out[0]);
        Assert.Equal(
            ["Everywhere(postgres-18)", "Everywhere(mysql-8.4)", "Only_mysql(mysql-8.4)", "Everywhere(sqlserver-2022)"],
            ran
        );
        Assert.Equal("result: 5 passed, 0 failed, 0 skipped", run.Out[^1]);
    }

    // A2

    [Fact]
    public async Task A2_a_failing_test_prints_its_name_server_and_indented_message_and_the_rows_after_it_still_run()
    {
        TaskCompletionSource never = new();
        using ManualResetEventSlim release = new();
        BehaviourTest[] tests =
        [
            new("Fails_check", (_, _) => throw new BehaviourFailedException("expected 1\nbut was 2"), []),
            new("Throws_other", (_, _) => throw new InvalidOperationException("boom"), []),
            new("Awaits_past_the_limit", (_, _) => never.Task, []),
            new(
                "Blocks_the_thread",
                (_, _) =>
                {
                    release.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
                    return Task.CompletedTask;
                },
                []
            ),
            Recording([], "Works"),
        ];

        HostRun run;
        try
        {
            run = await RunHostAsync([], new DatabaseAnnouncement(true, [Postgres], []), tests);
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(1, run.Exit);
        Assert.Equal("darkraise-data-tests: tests 5, servers 1", run.Out[0]);
        Assert.Matches($"^pass Announcement_is_usable {Seconds} s$", run.Out[1]);

        Assert.Matches($"^FAIL Fails_check\\(postgres-18\\) {Seconds} s$", run.Out[2]);
        Assert.Equal("  expected 1", run.Out[3]);
        Assert.Equal("  but was 2", run.Out[4]);

        Assert.Matches($"^FAIL Throws_other\\(postgres-18\\) {Seconds} s$", run.Out[5]);
        Assert.Matches(@"^  (\S+\.)?InvalidOperationException: boom$", run.Out[6]);

        Assert.Matches($"^FAIL Awaits_past_the_limit\\(postgres-18\\) {Seconds} s$", run.Out[7]);
        Assert.StartsWith("  ", run.Out[8], StringComparison.Ordinal);
        Assert.NotEmpty(run.Out[8].Trim());

        Assert.Matches($"^FAIL Blocks_the_thread\\(postgres-18\\) {Seconds} s$", run.Out[9]);
        Assert.StartsWith("  ", run.Out[10], StringComparison.Ordinal);
        Assert.NotEmpty(run.Out[10].Trim());

        Assert.Matches($"^pass Works\\(postgres-18\\) {Seconds} s$", run.Out[11]);
        Assert.Equal("result: 2 passed, 4 failed, 0 skipped", run.Out[12]);
        Assert.Equal(13, run.Out.Length);
    }

    [Fact]
    public async Task A2_a_failure_of_the_behaviour_check_type_names_no_exception_type_before_its_message()
    {
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [Postgres], []),
            [new BehaviourTest("Fails_check", (_, _) => throw new BehaviourFailedException("no answer"), [])]
        );

        Assert.Equal(1, run.Exit);
        Assert.Equal("  no answer", run.Out[3]);
    }

    // A3

    [Fact]
    public async Task A3_an_announcement_with_problems_fails_with_every_problem_and_still_runs_every_usable_server()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [Postgres, MySql], ["first problem", "second problem"]),
            [Recording(ran, "Works")]
        );

        Assert.Equal(1, run.Exit);
        Assert.Equal("darkraise-data-tests: tests 1, servers 2", run.Out[0]);
        Assert.Matches($"^FAIL Announcement_is_usable {Seconds} s$", run.Out[1]);
        Assert.Equal("  first problem", run.Out[2]);
        Assert.Equal("  second problem", run.Out[3]);
        Assert.Matches($"^pass Works\\(postgres-18\\) {Seconds} s$", run.Out[4]);
        Assert.Matches($"^pass Works\\(mysql-8\\.4\\) {Seconds} s$", run.Out[5]);
        Assert.Equal("result: 2 passed, 1 failed, 0 skipped", run.Out[6]);
        Assert.Equal(["Works(postgres-18)", "Works(mysql-8.4)"], ran);
    }

    [Fact]
    public async Task A3_with_no_usable_server_the_single_result_Behaviour_suite_fails_with_the_row_sources_message()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync(
            [],
            new DatabaseAnnouncement(true, [], ["the file is broken"]),
            [Recording(ran, "Works")]
        );

        Assert.Equal(1, run.Exit);
        Assert.Equal("darkraise-data-tests: tests 1, servers 0", run.Out[0]);
        Assert.Matches($"^FAIL Announcement_is_usable {Seconds} s$", run.Out[1]);
        Assert.Equal("  the file is broken", run.Out[2]);
        Assert.Matches($"^FAIL Behaviour_suite {Seconds} s$", run.Out[3]);
        Assert.Equal("  no usable database server: see Announcement_is_usable", run.Out[4]);
        Assert.Equal("result: 0 passed, 2 failed, 0 skipped", run.Out[5]);
        Assert.Equal(6, run.Out.Length);
        Assert.Empty(ran);
    }

    // A4

    [Fact]
    public async Task A4_with_nothing_announced_both_results_are_skipped_no_test_runs_and_the_exit_is_0()
    {
        List<string> ran = [];
        HostRun run = await RunHostAsync([], new DatabaseAnnouncement(false, [], []), [Recording(ran, "Works")]);

        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Error);
        Assert.Equal(
            [
                "darkraise-data-tests: tests 1, servers 0",
                "skip Announcement_is_usable no database server announced (DARKRAISE_DATA_SERVERS)",
                "skip Behaviour_suite no database server announced (DARKRAISE_DATA_SERVERS)",
                "result: 0 passed, 0 failed, 2 skipped",
            ],
            run.Out
        );
        Assert.Empty(ran);
    }

    // A5

    [Fact]
    public async Task A5_fewer_results_than_the_minimum_returns_1_and_ends_with_the_ran_line()
    {
        DatabaseAnnouncement announcement = new(true, [Postgres, MySql, SqlServer], []);

        HostRun run = await RunHostAsync(["--minimum-expected-tests", "5"], announcement, [Recording([], "Works")]);

        Assert.Equal(1, run.Exit);
        Assert.Equal("result: 4 passed, 0 failed, 0 skipped", run.Out[^2]);
        Assert.Equal("ran 4 tests, expected at least 5", run.Out[^1]);
    }

    [Fact]
    public async Task A5_a_run_of_exactly_the_minimum_passes()
    {
        DatabaseAnnouncement announcement = new(true, [Postgres, MySql, SqlServer], []);

        HostRun run = await RunHostAsync(["--minimum-expected-tests", "4"], announcement, [Recording([], "Works")]);

        Assert.Equal(0, run.Exit);
        Assert.Equal("result: 4 passed, 0 failed, 0 skipped", run.Out[^1]);
        Assert.DoesNotContain(run.Out, line => line.StartsWith("ran ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A5_skipped_results_do_not_count_towards_the_minimum()
    {
        HostRun run = await RunHostAsync(
            ["--minimum-expected-tests", "1"],
            new DatabaseAnnouncement(false, [], []),
            [Recording([], "Works")]
        );

        Assert.Equal(1, run.Exit);
        Assert.Equal("result: 0 passed, 0 failed, 2 skipped", run.Out[^2]);
        Assert.Equal("ran 0 tests, expected at least 1", run.Out[^1]);
    }

    [Fact]
    public async Task A5_failed_results_count_as_run_and_the_exit_is_1_for_the_failure_alone()
    {
        BehaviourTest[] tests = [new("Fails", (_, _) => throw new BehaviourFailedException("x"), [])];
        DatabaseAnnouncement announcement = new(true, [Postgres], []);

        HostRun enough = await RunHostAsync(["--minimum-expected-tests", "2"], announcement, tests);
        Assert.Equal(1, enough.Exit);
        Assert.DoesNotContain(enough.Out, line => line.StartsWith("ran ", StringComparison.Ordinal));

        HostRun tooFew = await RunHostAsync(["--minimum-expected-tests", "3"], announcement, tests);
        Assert.Equal(1, tooFew.Exit);
        Assert.Equal("ran 2 tests, expected at least 3", tooFew.Out[^1]);
    }

    // A6

    [Fact]
    public async Task A6_a_malformed_command_line_prints_one_usage_line_returns_2_runs_nothing_and_writes_no_file()
    {
        string directory = TemporaryDirectory();
        try
        {
            string results = Path.Combine(directory, "never", "out.trx");
            string[][] cases =
            [
                ["--bogus"],
                ["positional"],
                ["--results"],
                ["--minimum-expected-tests"],
                ["--minimum-expected-tests", "abc"],
                ["--minimum-expected-tests", "-1"],
                ["--minimum-expected-tests", "1.5"],
                ["--minimum-expected-tests", ""],
                ["--results", results, "--bogus"],
                ["--results", results, "--minimum-expected-tests"],
                ["--results", results, "--minimum-expected-tests", "many"],
            ];
            foreach (string[] arguments in cases)
            {
                List<string> ran = [];
                string label = string.Join(' ', arguments);
                HostRun run = await RunHostAsync(
                    arguments,
                    new DatabaseAnnouncement(true, [Postgres], []),
                    [Recording(ran, "Works")]
                );

                Assert.True(run.Exit == 2, $"exit for [{label}] was {run.Exit}");
                Assert.True(run.Error.Length == 1, $"[{label}] printed {run.Error.Length} lines on standard error");
                Assert.StartsWith("usage", run.Error[0], StringComparison.OrdinalIgnoreCase);
                Assert.True(run.Out.Length == 0, $"[{label}] printed on standard output: {string.Join('|', run.Out)}");
                Assert.True(ran.Count == 0, $"[{label}] ran a test");
                Assert.False(Directory.Exists(Path.Combine(directory, "never")), $"[{label}] created the results directory");
                Assert.False(File.Exists(results), $"[{label}] wrote a results file");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task A6_a_minimum_of_zero_is_a_valid_non_negative_integer()
    {
        HostRun run = await RunHostAsync(
            ["--minimum-expected-tests", "0"],
            new DatabaseAnnouncement(false, [], []),
            [Recording([], "Works")]
        );

        Assert.Equal(0, run.Exit);
        Assert.Empty(run.Error);
    }

    // A7

    [Fact]
    public async Task A7_the_results_file_in_a_new_directory_is_read_by_the_summary_script()
    {
        string directory = TemporaryDirectory();
        try
        {
            string results = Path.Combine(directory, "deeper", "still", "data-aot.trx");
            BehaviourTest[] tests =
            [
                Recording([], "Works"),
                new("Fails", (_, _) => throw new BehaviourFailedException("expected 1\nbut was 2"), []),
                new("Takes_two_seconds", (_, token) => Task.Delay(TimeSpan.FromMilliseconds(2100), token), []),
            ];

            Stopwatch clock = Stopwatch.StartNew();
            HostRun run = await RunHostAsync(
                ["--results", results],
                new DatabaseAnnouncement(true, [Postgres], []),
                tests,
                TimeSpan.FromSeconds(30)
            );
            double elapsed = clock.Elapsed.TotalSeconds;

            Assert.Equal(1, run.Exit);
            Assert.True(File.Exists(results));
            (int exit, string text) = RunPython(["tools/ci-summary.py", "--suite", "aot=" + Path.GetDirectoryName(results)]);
            Assert.Equal(0, exit);
            // The run's duration is wall-clock time: at least the 2.1 s task, at most what this test measured around it.
            Match row = SummaryRow().Match(text);
            Assert.True(row.Success, text);
            Assert.InRange(int.Parse(row.Groups[1].Value, CultureInfo.InvariantCulture), 2, (int)Math.Ceiling(elapsed));
            Assert.Contains("`Fails(postgres-18)`: expected 1", text, StringComparison.Ordinal);
            Assert.DoesNotContain("but was 2", text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task A7_a_run_with_nothing_announced_is_summarised_as_two_skipped_results()
    {
        string directory = TemporaryDirectory();
        try
        {
            string results = Path.Combine(directory, "out", "data-aot.trx");
            HostRun run = await RunHostAsync(
                ["--results", results],
                new DatabaseAnnouncement(false, [], []),
                [Recording([], "Works")]
            );

            Assert.Equal(0, run.Exit);
            (int exit, string text) = RunPython(["tools/ci-summary.py", "--suite", "aot=" + Path.GetDirectoryName(results)]);
            Assert.Equal(0, exit);
            Assert.Contains("| aot | 2 | 0 | 0 | 2 |", text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A7_the_writers_output_for_the_fixed_results_equals_the_committed_fixture_as_an_xml_document()
    {
        string directory = TemporaryDirectory();
        try
        {
            string written = Path.Combine(directory, "out.trx");
            DateTimeOffset start = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
            TrxReport.Write(
                written,
                start,
                start.AddSeconds(7),
                [
                    new SuiteResult("Announcement_is_usable", SuiteOutcome.Passed, TimeSpan.FromMilliseconds(250), null),
                    new SuiteResult(
                        "Server_answers_its_opening_exchange(mysql-8.4)",
                        SuiteOutcome.Failed,
                        TimeSpan.FromSeconds(5),
                        "mysql-8.4: no answer within 5000 ms\nsecond line"
                    ),
                    new SuiteResult("Behaviour_suite", SuiteOutcome.Skipped, TimeSpan.Zero, DatabaseServers.NotAnnounced),
                ]
            );

            string fixture = Path.Combine(RepositoryRoot(), "tools", "tests", "fixtures", "trx", "data-aot.trx");
            Assert.True(
                XNode.DeepEquals(XDocument.Load(fixture).Root, XDocument.Load(written).Root),
                $"the writer's output differs from {fixture}:\n{File.ReadAllText(written)}"
            );
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A7_both_sides_name_the_same_fixture_file()
    {
        string root = RepositoryRoot();
        Assert.Contains(
            "data-aot.trx",
            File.ReadAllText(Path.Combine(root, "tools", "tests", "test_ci_summary.py")),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "data-aot.trx",
            string.Concat(
                Directory
                    .EnumerateFiles(Path.Combine(root, "tests", "Darkraise.Tests", "Data", "Aot"), "*.cs")
                    .Where(path => !path.EndsWith(".acceptance.cs", StringComparison.Ordinal))
                    .Select(File.ReadAllText)
            ),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A7_the_file_exists_with_no_result_before_the_first_one_and_holds_every_finished_result_after_each()
    {
        string directory = TemporaryDirectory();
        try
        {
            string results = Path.Combine(directory, "data-aot.trx");
            List<(string Where, int? Count)> snapshots = [];
            void Snapshot(string where) => snapshots.Add((where, File.Exists(results) ? ResultCount(results) : null));

            BehaviourTest Observing(string name) =>
                new(
                    name,
                    (_, _) =>
                    {
                        Snapshot(name);
                        return Task.CompletedTask;
                    },
                    []
                );

            HostRun run = await RunHostAsync(
                ["--results", results],
                new DatabaseAnnouncement(true, [Postgres], []),
                [Observing("First"), Observing("Second"), Observing("Third")],
                TimeSpan.FromSeconds(30),
                () =>
                {
                    Snapshot("clock");
                    return DateTimeOffset.UtcNow;
                }
            );

            Assert.Equal(0, run.Exit);
            int?[] existing = [.. snapshots.Where(snapshot => snapshot.Count is not null).Select(snapshot => snapshot.Count)];
            Assert.Equal(0, existing[0]);
            Assert.Equal(existing.OrderBy(count => count), existing);
            Assert.Equal(1, snapshots.Single(snapshot => snapshot.Where == "First").Count);
            Assert.Equal(2, snapshots.Single(snapshot => snapshot.Where == "Second").Count);
            Assert.Equal(3, snapshots.Single(snapshot => snapshot.Where == "Third").Count);
            Assert.Equal(4, ResultCount(results));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task A7_a_path_that_cannot_be_written_returns_1_names_the_path_and_runs_no_test()
    {
        string directory = TemporaryDirectory();
        try
        {
            string blocker = Path.Combine(directory, "a-file");
            await File.WriteAllTextAsync(blocker, "not a directory", TestContext.Current.CancellationToken);
            string results = Path.Combine(blocker, "sub", "data-aot.trx");
            List<string> ran = [];

            HostRun run = await RunHostAsync(
                ["--results", results],
                new DatabaseAnnouncement(true, [Postgres], []),
                [Recording(ran, "Works")]
            );

            Assert.Equal(1, run.Exit);
            Assert.Empty(ran);
            Assert.Contains(run.Error, line => line.Contains(results, StringComparison.Ordinal));
            Assert.DoesNotContain(run.Out, line => line.StartsWith("pass ", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // A8

    private static string AppProject(string root) =>
        Path.Combine(root, "tests", "Darkraise.Data.AotTests", "Darkraise.Data.AotTests.csproj");

    private static string LibraryProject(string root) =>
        Path.Combine(root, "tests", "Darkraise.Data.Testing", "Darkraise.Data.Testing.csproj");

    private static string[] ProjectFiles(string root) =>
        [
            AppProject(root),
            LibraryProject(root),
            Path.Combine(root, "tests", "Directory.Build.props"),
            Path.Combine(root, "Directory.Build.props"),
        ];

    [Fact]
    public void A8_the_app_project_has_no_package_reference_sets_the_three_switches_and_references_only_two_projects()
    {
        XDocument project = XDocument.Load(AppProject(RepositoryRoot()));

        Assert.DoesNotContain(project.Descendants(), element => element.Name.LocalName == "PackageReference");
        foreach (string name in new[] { "PublishAot", "IsAotCompatible", "TreatWarningsAsErrors" })
        {
            string[] values =
            [
                .. project.Descendants().Where(element => element.Name.LocalName == name).Select(element => element.Value.Trim()),
            ];
            Assert.True(
                values.Length > 0 && values.All(value => value.Equals("true", StringComparison.OrdinalIgnoreCase)),
                $"{name} is {string.Join(',', values)}"
            );
        }
        string[] references =
        [
            .. project
                .Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension((string)element.Attribute("Include")!)),
        ];
        Assert.All(references, reference => Assert.Contains(reference, new[] { "Darkraise.Data.Testing", "Darkraise" }));
    }

    [Fact]
    public void A8_the_apps_assembly_references_no_xunit_assembly()
    {
        string[] names = [.. typeof(SuiteHost).Assembly.GetReferencedAssemblies().Select(name => name.Name ?? "")];

        Assert.DoesNotContain(names, name => name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(BehaviourSuite).Assembly.GetReferencedAssemblies(),
            name => (name.Name ?? "").StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void A8_no_project_file_silences_a_trim_or_aot_warning_or_switches_the_analysis_off()
    {
        string[] switches =
        [
            "SuppressTrimAnalysisWarnings",
            "EnableTrimAnalyzer",
            "EnableAotAnalyzer",
            "IlcTreatWarningsAsErrors",
            "ILLinkTreatWarningsAsErrors",
        ];
        List<string> problems = [];
        foreach (string file in ProjectFiles(RepositoryRoot()).Where(File.Exists))
        {
            foreach (XElement element in XDocument.Load(file).Descendants())
            {
                string name = element.Name.LocalName;
                if (name is "NoWarn" or "WarningsNotAsErrors" && TrimOrAotCode().IsMatch(element.Value))
                    problems.Add($"{file}: {name} = {element.Value}");
                if (switches.Contains(name))
                    problems.Add($"{file}: sets {name}");
            }
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void A8_neither_assembly_carries_an_assembly_or_module_level_unconditional_suppression()
    {
        foreach (Assembly assembly in new[] { typeof(SuiteHost).Assembly, typeof(BehaviourSuite).Assembly })
        {
            Assert.DoesNotContain(
                assembly.GetCustomAttributesData(),
                attribute => attribute.AttributeType.Name == "UnconditionalSuppressMessageAttribute"
            );
            foreach (Module module in assembly.Modules)
            {
                Assert.DoesNotContain(
                    module.GetCustomAttributesData(),
                    attribute => attribute.AttributeType.Name == "UnconditionalSuppressMessageAttribute"
                );
            }
        }
        string root = RepositoryRoot();
        foreach (string project in new[] { "Darkraise.Data.AotTests", "Darkraise.Data.Testing" })
        {
            foreach (
                string source in Directory.EnumerateFiles(
                    Path.Combine(root, "tests", project),
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                if (source.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                    continue;
                Assert.DoesNotMatch(@"\[\s*(assembly|module)\s*:[^\]]*UnconditionalSuppressMessage", File.ReadAllText(source));
            }
        }
    }

    [Fact]
    public void A8_the_project_is_in_the_solution()
    {
        XDocument solution = XDocument.Load(Path.Combine(RepositoryRoot(), "Darkraise Framework.slnx"));

        Assert.Contains(
            solution
                .Descendants()
                .Where(element => element.Name.LocalName == "Project")
                .Select(element => (string?)element.Attribute("Path")),
            path => path is not null && path.Replace('\\', '/') == "tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"
        );
    }

    [GeneratedRegex(@"\| aot \| 4 \| 3 \| 1 \| 0 \| (\d+) s \|")]
    private static partial Regex SummaryRow();

    [GeneratedRegex(@"\bIL[23]\d{3}\b")]
    private static partial Regex TrimOrAotCode();

    // A17

    [Fact]
    public async Task A17_a_test_that_blocks_its_thread_fails_at_the_limit_with_the_message_of_one_that_awaits_past_it()
    {
        TaskCompletionSource never = new();
        using ManualResetEventSlim release = new();
        BehaviourTest awaiting = new("Slow", (_, _) => never.Task, []);
        BehaviourTest blocking = new(
            "Slow",
            (_, _) =>
            {
                release.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
                return Task.CompletedTask;
            },
            []
        );
        TimeSpan limit = TimeSpan.FromMilliseconds(400);

        try
        {
            BehaviourFailedException late = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
                BehaviourRunner.RunAsync(awaiting, Postgres, limit, CancellationToken.None)
            );

            Stopwatch watch = Stopwatch.StartNew();
            BehaviourFailedException blocked = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
                BehaviourRunner.RunAsync(blocking, Postgres, limit, CancellationToken.None)
            );
            watch.Stop();

            Assert.Equal(late.Message, blocked.Message);
            Assert.True(
                watch.Elapsed < TimeSpan.FromSeconds(10),
                $"the caller got control back after {watch.Elapsed.TotalSeconds:0.0} s, with a limit of 0.4 s"
            );
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A17_the_call_returns_control_at_the_limit_even_when_the_test_blocks_before_its_first_await()
    {
        using ManualResetEventSlim release = new();
        BehaviourTest blocking = new(
            "Blocks",
            (_, _) =>
            {
                release.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
                return Task.CompletedTask;
            },
            []
        );

        try
        {
            Task call = BehaviourRunner.RunAsync(blocking, Postgres, TimeSpan.FromMilliseconds(400), CancellationToken.None);
            Task finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            Assert.Same(call, finished);
            await Assert.ThrowsAsync<BehaviourFailedException>(() => call);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void A17_the_default_limit_is_60_seconds_and_the_xunit_host_declares_no_limit_of_its_own()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), BehaviourRunner.DefaultLimit);

        Type host = typeof(BehaviourSuiteTests);
        FieldInfo[] fields =
        [
            .. host.GetFields(
                BindingFlags.DeclaredOnly
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Static
                    | BindingFlags.Instance
            ),
        ];
        Assert.DoesNotContain(fields, field => field.FieldType == typeof(TimeSpan));
        Assert.DoesNotContain(fields, field => field.Name.Contains("limit", StringComparison.OrdinalIgnoreCase));
        string source = File.ReadAllText(
            Path.Combine(RepositoryRoot(), "tests", "Darkraise.Tests", "Data", "Behaviour", "BehaviourSuiteTests.cs")
        );
        Assert.DoesNotContain("TimeSpan.From", source, StringComparison.Ordinal);
        Assert.Contains("BehaviourRunner.DefaultLimit", source, StringComparison.Ordinal);
    }

    // A18

    private static Type DynamicType(string typeName, Action<TypeBuilder> shape)
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("acceptance-" + typeName),
            AssemblyBuilderAccess.Run
        );
        TypeBuilder type = assembly
            .DefineDynamicModule("module")
            .DefineType(typeName, TypeAttributes.Public | TypeAttributes.Class);
        shape(type);
        return type.CreateType();
    }

    private static CustomAttributeBuilder Trait(string name, string value) =>
        new(typeof(TraitAttribute).GetConstructor([typeof(string), typeof(string)])!, [name, value]);

    private static void Method(TypeBuilder type, string name, CustomAttributeBuilder? trait)
    {
        MethodBuilder method = type.DefineMethod(
            name,
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(void),
            Type.EmptyTypes
        );
        if (trait is not null)
            method.SetCustomAttribute(trait);
        method.GetILGenerator().Emit(OpCodes.Ret);
    }

    [Fact]
    public void A18_a_method_that_carries_the_database_trait_outside_the_behaviour_host_is_reported()
    {
        Type type = DynamicType("Elsewhere", builder => Method(builder, "Needs_a_server", Trait("Category", "Database")));

        Assert.Equal(["Elsewhere.Needs_a_server"], DatabaseTraitGuard.Outside([type]));
    }

    [Fact]
    public void A18_a_class_that_carries_the_database_trait_outside_the_behaviour_host_is_reported()
    {
        Type type = DynamicType(
            "Marked",
            builder =>
            {
                builder.SetCustomAttribute(Trait("Category", "Database"));
                Method(builder, "Plain", null);
            }
        );

        Assert.Equal(["Marked"], DatabaseTraitGuard.Outside([type]));
    }

    [Fact]
    public void A18_another_trait_or_none_is_not_reported_and_the_behaviour_host_is_the_only_carrier_in_the_core_suite()
    {
        Type other = DynamicType("Other", builder => Method(builder, "Slow", Trait("Category", "Timing")));
        Type none = DynamicType("None", builder => Method(builder, "Plain", null));

        Assert.Empty(DatabaseTraitGuard.Outside([other, none, typeof(BehaviourSuiteTests)]));
        Assert.Empty(
            DatabaseTraitGuard.Outside(
                typeof(DataAotTestAppAcceptanceTests)
                    .Assembly.GetTypes()
                    .Where(type =>
                        !type.FullName!.StartsWith(typeof(DatabaseTraitGuardTests).FullName + "+", StringComparison.Ordinal)
                    )
            )
        );
    }

    private static (int Exit, string Text) RunPython(string[] arguments)
    {
        ProcessStartInfo start = new("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryRoot(),
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment.Remove("GITHUB_STEP_SUMMARY");
        start.Environment.Remove("GITHUB_TOKEN");
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("python3 did not finish within 60 s");
        }
        process.WaitForExit();
        return (process.ExitCode, output.Result + errors.Result);
    }
}

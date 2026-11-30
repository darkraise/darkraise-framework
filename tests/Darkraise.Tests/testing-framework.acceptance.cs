// The differential and blocking-wait tests call the analysed APIs on purpose.
#pragma warning disable xUnit1031, xUnit2002, xUnit2015, xUnit2020, CA1068, CA2012, CA2263
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.AotTests;
using Darkraise.Tests.Testing.Containment;
using Darkraise.Tests.Testing.Generators;
using Darkraise.Tests.Testing.Running;
using Microsoft.CodeAnalysis;
using AotPlatform = Darkraise.AotTests.Platform;
using FwAssert = Darkraise.Testing.Assert;
using FwAssertionFailed = Darkraise.Testing.AssertionFailedException;
using FwCase = Darkraise.Testing.Running.TestCase;
using FwContext = Darkraise.Testing.TestContext;
using FwFailed = Darkraise.Testing.Running.TestFailedException;
using FwHost = Darkraise.Testing.Running.TestHost;
using FwOptions = Darkraise.Testing.Running.TestRunOptions;
using FwOutcome = Darkraise.Testing.Running.TestOutcome;
using FwRunner = Darkraise.Testing.Running.TestRunner;
using FwSummary = Darkraise.Testing.Running.TestRunSummary;

namespace Darkraise.Tests.Acceptance;

// Acceptance tests of the testing framework spec, written from its statements by the QA seat.
internal static class QaFramework
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    public const string Fixture = "Darkraise.Testing.Fixture.";

    public static FwCase Case(
        string id,
        Func<FwContext, ValueTask>? body = null,
        string? group = null,
        string[]? resources = null,
        bool alone = false,
        TimeSpan? timeout = null,
        string? skip = null,
        params (string Name, string Value)[] traits
    ) =>
        new()
        {
            Id = id,
            Group = group,
            Resources = resources ?? [],
            RunsAlone = alone,
            Timeout = timeout,
            Skip = skip,
            Traits = [.. traits.Select(t => new KeyValuePair<string, string>(t.Name, t.Value))],
            Body = body ?? (_ => default),
        };

    public static async Task<(int Code, string Out, string Err)> Host(
        IReadOnlyList<string> args,
        IReadOnlyList<FwCase> cases,
        CancellationToken token = default,
        TimeProvider? time = null
    )
    {
        StringWriter output = new();
        StringWriter error = new();
        int code = await FwHost.RunAsync(args, cases, output, error, time ?? TimeProvider.System, token);
        return (code, output.ToString(), error.ToString());
    }

    public static string Root() => Darkraise.Tests.Testing.Census.CallSiteCensus.RepositoryRoot();

    public static Dictionary<string, (string Outcome, string? Message, string? Output)> Trx(string file)
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        Dictionary<string, (string, string?, string?)> results = new(StringComparer.Ordinal);
        foreach (XElement result in XDocument.Load(file).Descendants(ns + "UnitTestResult"))
        {
            results[(string)result.Attribute("testName")!] = (
                (string)result.Attribute("outcome")!,
                result.Descendants(ns + "Message").FirstOrDefault()?.Value,
                result.Descendants(ns + "StdOut").FirstOrDefault()?.Value
            );
        }
        return results;
    }

    public static string NewDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "qa-testing-framework-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    // A writer that remembers how much of its text had been flushed.
    public sealed class FlushRecordingWriter : StringWriter
    {
        private readonly object gate = new();
        private string flushed = "";

        public string FlushedText
        {
            get
            {
                lock (gate)
                    return flushed;
            }
        }

        public override void Flush()
        {
            lock (gate)
                flushed = GetStringBuilder().ToString();
        }

        public override Task FlushAsync()
        {
            Flush();
            return Task.CompletedTask;
        }
    }
}

public sealed class TestingFrameworkRunnerAcceptanceTests
{
    // ---------------------------------------------------------------- A3

    [Fact]
    public async Task A3_scheduling_limits_hold_under_a_worker_cap()
    {
        object gate = new();
        int running = 0,
            maxRunning = 0,
            aloneActive = 0;
        List<string> violations = [];
        Dictionary<string, int> groupActive = [];
        Dictionary<string, int> resourceActive = [];
        Dictionary<string, List<string>> groupStarts = [];

        Func<FwContext, ValueTask> Body(string id, string? group, string? resource, bool alone) =>
            async _ =>
            {
                lock (gate)
                {
                    running++;
                    maxRunning = Math.Max(maxRunning, running);
                    if (aloneActive > 0)
                        violations.Add($"{id} started beside a run-alone case");
                    if (alone)
                    {
                        aloneActive++;
                        if (running != 1)
                            violations.Add($"run-alone {id} started with {running - 1} other(s)");
                    }
                    if (group is not null)
                    {
                        groupActive[group] = groupActive.GetValueOrDefault(group) + 1;
                        if (groupActive[group] > 1)
                            violations.Add($"{id} overlaps in group {group}");
                        if (!groupStarts.TryGetValue(group, out List<string>? starts))
                            groupStarts[group] = starts = [];
                        starts.Add(id);
                    }
                    if (resource is not null)
                    {
                        resourceActive[resource] = resourceActive.GetValueOrDefault(resource) + 1;
                        if (resourceActive[resource] > 1)
                            violations.Add($"{id} overlaps on resource {resource}");
                    }
                }
                await Task.Delay(15);
                lock (gate)
                {
                    running--;
                    if (alone)
                        aloneActive--;
                    if (group is not null)
                        groupActive[group]--;
                    if (resource is not null)
                        resourceActive[resource]--;
                }
            };

        List<FwCase> cases = [];
        for (int i = 0; i < 24; i++)
        {
            string group = "g" + (i % 4);
            cases.Add(QaFramework.Case($"G.{i:D2}", Body($"G.{i:D2}", group, null, false), group: group));
        }
        for (int i = 0; i < 8; i++)
            cases.Add(QaFramework.Case($"R.{i}", Body($"R.{i}", null, "shared", false), group: "r" + i, resources: ["shared"]));
        for (int i = 0; i < 8; i++)
            cases.Add(QaFramework.Case($"F.{i}", Body($"F.{i}", null, null, false), group: "f" + i));
        for (int i = 0; i < 2; i++)
            cases.Add(QaFramework.Case($"A.{i}", Body($"A.{i}", null, null, true), group: "a" + i, alone: true));

        (int code, _, _) = await QaFramework.Host(["--workers", "4"], cases);

        Assert.Equal(0, code);
        Assert.Empty(violations);
        Assert.InRange(maxRunning, 2, 4);
        foreach ((string group, List<string> starts) in groupStarts)
            Assert.Equal([.. starts.Order(StringComparer.Ordinal)], starts);
        Assert.Equal(6, groupStarts["g0"].Count);

        maxRunning = 0;
        (int single, _, _) = await QaFramework.Host(["--workers", "1"], cases);
        Assert.Equal(0, single);
        Assert.Equal(1, maxRunning);
    }

    // ---------------------------------------------------------------- A4

    [Fact]
    public async Task A4_a_cooperative_timeout_fails_at_its_limit_and_the_rest_run()
    {
        bool laterRan = false;
        FwCase slow = QaFramework.Case(
            "T.Slow",
            async ctx =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ctx.CancellationToken);
                }
                catch (OperationCanceledException) { }
            },
            timeout: TimeSpan.FromMilliseconds(300)
        );
        FwCase later = QaFramework.Case(
            "T.Later",
            _ =>
            {
                laterRan = true;
                return default;
            }
        );

        (int code, string output, string error) = await QaFramework.Host(["--workers", "1"], [slow, later]);

        Assert.Equal(1, code);
        Assert.True(laterRan);
        Assert.Matches(@"timed out after [0-9.,]+ s", output + error);
        Assert.Contains("FAIL", output);
    }

    // ---------------------------------------------------------------- A6

    [Fact]
    public async Task A6_a_test_without_a_timeout_fails_after_600_seconds_and_timeout_0_removes_the_default()
    {
        ManualTimeProvider time = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FwCase hang = QaFramework.Case(
            "D.Hang",
            async ctx =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ctx.CancellationToken);
                }
                catch (OperationCanceledException) { }
            }
        );
        Task<(int Code, string Out, string Err)> run = QaFramework.Host([], [hang], default, time);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        time.Advance(TimeSpan.FromSeconds(599));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(run.IsCompleted, "the test was failed before 600 s");

        for (int i = 0; i < 50 && !run.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        (int code, string output, string error) = await run.WaitAsync(
            TimeSpan.FromSeconds(30),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(1, code);
        Assert.Contains("timed out after 600 s", output + error);

        ManualTimeProvider noLimitTime = new();
        TaskCompletionSource startedAgain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ManualResetEventSlim release = new();
        FwCase held = QaFramework.Case(
            "D.Held",
            async _ =>
            {
                startedAgain.TrySetResult();
                await Task.Run(release.Wait);
            }
        );
        Task<(int Code, string Out, string Err)> unlimited = QaFramework.Host(["--timeout", "0"], [held], default, noLimitTime);
        await startedAgain.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        for (int i = 0; i < 5; i++)
        {
            noLimitTime.Advance(TimeSpan.FromSeconds(1000));
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        Assert.False(unlimited.IsCompleted, "--timeout 0 still failed the test");
        release.Set();
        (int freeCode, _, _) = await unlimited.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(0, freeCode);
    }

    // ---------------------------------------------------------------- A7

    [Fact]
    public async Task A7_the_start_line_is_flushed_before_the_body_and_the_journal_is_complete_after_each_test()
    {
        string dir = QaFramework.NewDirectory();
        try
        {
            string journal = Path.Combine(dir, "run.journal");
            QaFramework.FlushRecordingWriter error = new();
            string? flushedBeforeBody = null;
            string? journalDuringSecond = null;
            FwCase first = QaFramework.Case("S.First", _ => default);
            FwCase second = QaFramework.Case(
                "S.Second",
                _ =>
                {
                    flushedBeforeBody = error.FlushedText;
                    using FileStream stream = new(
                        journal,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete
                    );
                    using StreamReader reader = new(stream, Encoding.UTF8);
                    journalDuringSecond = reader.ReadToEnd();
                    return default;
                }
            );

            int code = await FwHost.RunAsync(
                ["--workers", "1", "--journal", journal],
                [first, second],
                new StringWriter(),
                error,
                TimeProvider.System,
                default
            );

            Assert.Equal(0, code);
            Assert.Contains("start S.Second\n", flushedBeforeBody!.Replace("\r\n", "\n"));
            Assert.Contains("start S.First\n", flushedBeforeBody.Replace("\r\n", "\n"));
            Assert.NotNull(journalDuringSecond);
            Assert.EndsWith("\n", journalDuringSecond);
            string[] lines = journalDuringSecond.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Contains(lines, line => line.StartsWith("end\tS.First\tPassed\t", StringComparison.Ordinal));
            Assert.Contains(lines, line => line == "start\tS.Second");
            Assert.DoesNotContain(lines, line => line.StartsWith("end\tS.Second", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- A9, A37, A38

    [Fact]
    public async Task A9_usage_errors_selection_and_the_exit_code_order()
    {
        int bodies = 0;
        FwCase Counting(string id) =>
            QaFramework.Case(
                id,
                _ =>
                {
                    Interlocked.Increment(ref bodies);
                    return default;
                }
            );
        FwCase failing = QaFramework.Case("X.Fails", _ => throw new FwFailed("no"));

        (int unknown, _, string unknownError) = await QaFramework.Host(["--bogus"], [Counting("X.A"), Counting("X.B")]);
        Assert.Equal(2, unknown);
        Assert.Equal(0, bodies);
        Assert.False(string.IsNullOrWhiteSpace(unknownError));

        (int unmatched, string out1, string err1) = await QaFramework.Host(["--filter", "nothing-like-this"], [Counting("X.A")]);
        Assert.Equal(3, unmatched);
        Assert.Contains("nothing-like-this", out1 + err1);
        Assert.Equal(0, bodies);

        (int few, _, _) = await QaFramework.Host(["--minimum-expected-tests", "5"], [Counting("X.A"), Counting("X.B")]);
        Assert.Equal(3, few);

        (int enough, _, _) = await QaFramework.Host(["--minimum-expected-tests", "2"], [Counting("X.A"), Counting("X.B")]);
        Assert.Equal(0, enough);

        // 2 beats 3 and 1.
        (int usageFirst, _, _) = await QaFramework.Host(
            ["--bogus", "--filter", "zzz", "--minimum-expected-tests", "9"],
            [failing]
        );
        Assert.Equal(2, usageFirst);

        // 1 beats 3.
        (int failedFirst, _, _) = await QaFramework.Host(["--minimum-expected-tests", "9"], [failing]);
        Assert.Equal(1, failedFirst);

        // 5 beats 3: the report cannot be written (its parent is a file) and fewer tests ran than expected.
        string dir = QaFramework.NewDirectory();
        try
        {
            string blocker = Path.Combine(dir, "file");
            File.WriteAllText(blocker, "x");
            (int unwritable, _, _) = await QaFramework.Host(
                ["--minimum-expected-tests", "9", "--results", Path.Combine(blocker, "r.trx")],
                [Counting("X.A")]
            );
            Assert.Equal(5, unwritable);

            // 1 beats 5.
            (int failedAndUnwritable, _, _) = await QaFramework.Host(["--results", Path.Combine(blocker, "r.trx")], [failing]);
            Assert.Equal(1, failedAndUnwritable);

            // 4 beats 1: the run is cancelled by its first test, which also fails.
            using CancellationTokenSource cancel = new();
            FwCase cancelling = QaFramework.Case(
                "X.Cancels",
                _ =>
                {
                    cancel.Cancel();
                    throw new FwFailed("fails while cancelling");
                }
            );
            (int ended, _, _) = await QaFramework.Host(["--workers", "1"], [cancelling, Counting("X.Later")], cancel.Token);
            Assert.Equal(4, ended);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task A37_trait_and_filter_selection_is_repeatable_and_combined()
    {
        FwCase[] cases =
        [
            QaFramework.Case("N.One", traits: [("Kind", "a")]),
            QaFramework.Case("N.Two", traits: [("Kind", "b")]),
            QaFramework.Case("N.Three", traits: [("Kind", "a"), ("Slow", "yes")]),
            QaFramework.Case("M.Four", traits: [("Other", "z")]),
            QaFramework.Case("M.Five"),
        ];

        async Task<string[]> List(params string[] args)
        {
            (int code, string output, _) = await QaFramework.Host(["--list", .. args], cases);
            Assert.Equal(0, code);
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToArray();
        }

        Assert.Equal(["N.One", "N.Three"], await List("--trait", "Kind=a"));
        Assert.Equal(["N.One", "N.Two", "N.Three"], await List("--trait", "Kind=a", "--trait", "Kind=b"));
        Assert.Equal(["N.One", "N.Three", "M.Four"], await List("--trait", "Kind=a", "--trait", "Other=z"));
        Assert.Equal(["N.One", "N.Two", "M.Four", "M.Five"], await List("--not-trait", "Slow=yes"));
        Assert.Equal(["N.Two", "M.Four", "M.Five"], await List("--not-trait", "Slow=yes", "--not-trait", "Kind=a"));
        Assert.Equal(["N.One"], await List("--trait", "Kind=a", "--not-trait", "Slow=yes", "--filter", "N."));
        Assert.Equal(["N.One", "M.Four"], await List("--filter", "One", "--filter", "Four"));
        Assert.Equal(["N.Two"], await List("--filter", "N.", "--trait", "Kind=b"));
        Assert.Equal(["N.One", "N.Two", "N.Three", "M.Four", "M.Five"], await List());
    }

    [Fact]
    public async Task A38_two_cases_with_one_id_fail_the_run_before_any_test_starts()
    {
        int bodies = 0;
        FwCase Counting(string id) =>
            QaFramework.Case(
                id,
                _ =>
                {
                    Interlocked.Increment(ref bodies);
                    return default;
                }
            );

        (int code, string output, string error) = await QaFramework.Host(
            [],
            [Counting("Same.Id"), Counting("Other"), Counting("Same.Id")]
        );

        Assert.NotEqual(0, code);
        Assert.Equal(0, bodies);
        Assert.DoesNotContain("start ", error);
        Assert.DoesNotContain("result:", output);
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            FwRunner.RunAsync(
                [Counting("Same.Id"), Counting("Same.Id")],
                new FwOptions(),
                new StringWriter(),
                new StringWriter(),
                TimeProvider.System,
                default
            )
        );
        Assert.Equal(0, bodies);
    }

    // ---------------------------------------------------------------- A15, A29, A40

    [Fact]
    public async Task A15_skips_give_a_skipped_result_with_the_reason_and_do_not_fail_the_run()
    {
        FwCase[] cases =
        [
            QaFramework.Case(
                "K.ByAssert",
                _ =>
                {
                    FwAssert.Skip("because-a");
                    return default;
                }
            ),
            QaFramework.Case(
                "K.When",
                _ =>
                {
                    FwAssert.SkipWhen(true, "because-b");
                    return default;
                }
            ),
            QaFramework.Case(
                "K.Unless",
                _ =>
                {
                    FwAssert.SkipUnless(false, "because-c");
                    return default;
                }
            ),
            QaFramework.Case(
                "K.NotSkippedWhen",
                _ =>
                {
                    FwAssert.SkipWhen(false, "never");
                    FwAssert.SkipUnless(true, "never");
                    return default;
                }
            ),
            QaFramework.Case("K.ByCase", skip: "because-d"),
        ];

        StringWriter output = new();
        StringWriter error = new();
        FwSummary summary = await FwRunner.RunAsync(cases, new FwOptions(), output, error, TimeProvider.System, default);
        (int code, string text, _) = await QaFramework.Host([], cases);

        Assert.Equal(1, summary.Passed);
        Assert.Equal(4, summary.Skipped);
        Assert.Equal(0, summary.Failed);
        Assert.All(summary.Results.Where(r => r.Case.Id != "K.NotSkippedWhen"), r => Assert.Equal(FwOutcome.Skipped, r.Outcome));
        string[] reasons = ["because-a", "because-b", "because-c", "because-d"];
        foreach (string reason in reasons)
        {
            Assert.Contains(summary.Results, r => r.Message is not null && r.Message.Contains(reason, StringComparison.Ordinal));
            Assert.Contains("skip ", text);
            Assert.Contains(reason, text);
        }
        Assert.Equal(0, code);
    }

    [Fact]
    public async Task A15_the_fixture_skips_by_attribute_and_by_assert_and_exits_0()
    {
        FixtureResult result = FixtureProcess.Run(["--filter", "Kind03Skip"], QaFramework.Limit);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("skipped by its attribute", result.Output);
        Assert.Contains("skipped by Assert.Skip", result.Output);
        Assert.Matches(@"result: 0 passed, 0 failed, 2 skipped|result: 0 passed, 2 skipped", result.Output);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A29_the_runner_never_sets_the_culture_and_a_test_cannot_leak_one()
    {
        CultureInfo started = CultureInfo.CurrentCulture;
        CultureInfo startedUi = CultureInfo.CurrentUICulture;
        CultureInfo other = started.Name == "fr-FR" ? new CultureInfo("de-DE") : new CultureInfo("fr-FR");
        List<string> seen = [];
        List<string> seenUi = [];

        FwCase Observer(string id) =>
            QaFramework.Case(
                id,
                _ =>
                {
                    seen.Add(CultureInfo.CurrentCulture.Name);
                    seenUi.Add(CultureInfo.CurrentUICulture.Name);
                    return default;
                }
            );
        FwCase setter = QaFramework.Case(
            "C.Sets",
            _ =>
            {
                CultureInfo.CurrentCulture = other;
                CultureInfo.CurrentUICulture = other;
                return default;
            }
        );

        (int code, _, _) = await QaFramework.Host(
            ["--workers", "1"],
            [Observer("C.A"), setter, Observer("C.B"), Observer("C.C")]
        );

        Assert.Equal(0, code);
        Assert.Equal([started.Name, started.Name, started.Name], seen);
        Assert.Equal([startedUi.Name, startedUi.Name, startedUi.Name], seenUi);
        Assert.Equal(started.Name, CultureInfo.CurrentCulture.Name);
    }

    [Fact]
    public async Task A40_other_exceptions_fail_with_type_and_message_and_output_reaches_the_trx()
    {
        string dir = QaFramework.NewDirectory();
        try
        {
            FwCase[] cases =
            [
                QaFramework.Case("E.Throws", _ => throw new InvalidOperationException("boom-message")),
                QaFramework.Case("E.Plain", _ => throw new FwFailed("exactly this")),
                QaFramework.Case(
                    "E.Assert",
                    _ =>
                    {
                        FwAssert.Equal(1, 2);
                        return default;
                    }
                ),
                QaFramework.Case(
                    "E.Output",
                    ctx =>
                    {
                        ctx.TestOutputHelper.WriteLine("line-one");
                        FwContext.Current.TestOutputHelper.WriteLine("line-two");
                        return default;
                    }
                ),
            ];
            string trx = Path.Combine(dir, "r.trx");

            (int code, string output, _) = await QaFramework.Host(["--workers", "1", "--results", trx], cases);

            Assert.Equal(1, code);
            Dictionary<string, (string Outcome, string? Message, string? Output)> results = QaFramework.Trx(trx);
            Assert.Equal("Failed", results["E.Throws"].Outcome);
            Assert.Contains("InvalidOperationException", results["E.Throws"].Message);
            Assert.Contains("boom-message", results["E.Throws"].Message);
            Assert.Contains("InvalidOperationException", output);
            Assert.Equal("Failed", results["E.Plain"].Outcome);
            Assert.Equal("exactly this", results["E.Plain"].Message!.Trim());
            Assert.Equal("Failed", results["E.Assert"].Outcome);
            Assert.Equal("Passed", results["E.Output"].Outcome);
            Assert.Contains("line-one", results["E.Output"].Output);
            Assert.Contains("line-two", results["E.Output"].Output);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- A30, A31, A33

    [Fact]
    public async Task A30_the_runner_returns_ended_early_in_process_and_never_ends_the_process_or_registers_a_signal()
    {
        ManualTimeProvider time = new();
        using ManualResetEventSlim release = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FwCase blocked = QaFramework.Case(
            "B.Blocks",
            _ =>
            {
                started.TrySetResult();
                release.Wait();
                return default;
            },
            timeout: TimeSpan.FromSeconds(1)
        );
        FwCase never = QaFramework.Case("B.Never");

        Task<FwSummary> run = FwRunner.RunAsync(
            [blocked, never],
            new FwOptions { Workers = 1 },
            new StringWriter(),
            new StringWriter(),
            time,
            default
        );
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        for (int i = 0; i < 100 && !run.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(40, TestContext.Current.CancellationToken);
        }
        FwSummary summary = await run.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        release.Set();

        Assert.True(summary.EndedEarly);
        Assert.Equal(FwOutcome.Failed, summary.Results.Single(r => r.Case.Id == "B.Blocks").Outcome);
        Assert.Equal(FwOutcome.NotRun, summary.Results.Single(r => r.Case.Id == "B.Never").Outcome);

        string folder = Path.Combine(QaFramework.Root(), "src/Darkraise.Testing");
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (
                relative.StartsWith("obj/", StringComparison.Ordinal)
                || relative.StartsWith("bin/", StringComparison.Ordinal)
                || relative == "Running/TestHost.cs"
            )
                continue;
            string text = File.ReadAllText(file);
            Assert.DoesNotMatch(
                @"PosixSignalRegistration|Console\.CancelKeyPress|Environment\.Exit|Environment\.FailFast|ProcessExit",
                text
            );
        }
    }

    [Fact]
    public void A31_a_cancelled_aot_run_returns_1_and_runs_no_later_check()
    {
        using CancellationTokenSource cancel = new();
        List<string> ran = [];
        Check Make(string name, Action? extra = null) =>
            new(
                "QaModule",
                name,
                _ =>
                {
                    ran.Add(name);
                    extra?.Invoke();
                }
            );
        Check[] checks = [Make("one"), Make("two", cancel.Cancel), Make("three"), Make("four")];

        StringWriter output = new();
        StringWriter error = new();
        int code = CheckHost.Run([], checks, AotPlatform.Current(), output, error, () => DateTimeOffset.UtcNow, cancel.Token);

        Assert.Equal(1, code);
        Assert.Equal(["one", "two"], ran);

        ran.Clear();
        using CancellationTokenSource unused = new();
        int clean = CheckHost.Run(
            [],
            [Make("a"), Make("b")],
            AotPlatform.Current(),
            new StringWriter(),
            new StringWriter(),
            () => DateTimeOffset.UtcNow,
            unused.Token
        );
        Assert.Equal(0, clean);
        Assert.Equal(["a", "b"], ran);
    }

    [Fact]
    public async Task A33_with_eight_workers_every_journal_line_parses_and_each_failure_block_is_contiguous()
    {
        string dir = QaFramework.NewDirectory();
        try
        {
            string journal = Path.Combine(dir, "run.journal");
            List<FwCase> cases = [];
            for (int i = 0; i < 160; i++)
            {
                int n = i;
                cases.Add(
                    QaFramework.Case(
                        $"P.T{n:D3}",
                        async _ =>
                        {
                            await Task.Yield();
                            Thread.Sleep(n % 3);
                            if (n % 4 == 0)
                                throw new FwFailed($"first {n}\nsecond {n}\nthird {n}");
                        },
                        group: "p" + n
                    )
                );
            }
            StringWriter output = new();
            StringWriter error = new();

            int code = await FwHost.RunAsync(
                ["--workers", "8", "--journal", journal, "--verbose"],
                cases,
                output,
                error,
                TimeProvider.System,
                default
            );

            Assert.Equal(1, code);
            string[] lines = File.ReadAllText(journal).Split('\n');
            Assert.Equal("", lines[^1]);
            lines = lines[..^1];
            Assert.Equal("darkraise-journal", lines[0].Split('\t')[0]);
            Assert.Equal(160, lines.Count(l => l.StartsWith("case\t", StringComparison.Ordinal)));
            Assert.Equal(160, lines.Count(l => l.StartsWith("end\t", StringComparison.Ordinal)));
            Assert.Equal(160, lines.Count(l => l.StartsWith("start\t", StringComparison.Ordinal)));
            foreach (string line in lines)
                Assert.Contains(line.Split('\t')[0], new[] { "darkraise-journal", "case", "start", "end" });
            foreach (string line in lines.Where(l => l.StartsWith("end\t", StringComparison.Ordinal)))
            {
                string[] fields = line.Split('\t');
                Assert.True(fields.Length >= 4, line);
                Assert.Contains(fields[2], new[] { "Passed", "Failed", "Skipped", "NotRun" });
                Assert.True(long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out _), line);
            }

            string[] console = output.ToString().Replace("\r\n", "\n").Split('\n');
            int failBlocks = 0;
            for (int i = 0; i < console.Length; i++)
            {
                Match match = Regex.Match(console[i], @"^FAIL (\S+) .*$");
                if (!match.Success)
                    continue;
                failBlocks++;
                int n = int.Parse(match.Groups[1].Value[3..], CultureInfo.InvariantCulture);
                Assert.Equal($"  first {n}", console[i + 1]);
                Assert.Equal($"  second {n}", console[i + 2]);
                Assert.Equal($"  third {n}", console[i + 3]);
            }
            Assert.Equal(40, failBlocks);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
public sealed class TestingFrameworkProcessAcceptanceTests : IDisposable
{
    private static readonly string[] AfterIds = ["First", "Second", "Third"];
    private readonly string dir = QaFramework.NewDirectory();

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private string F(string name) => Path.Combine(dir, name);

    private static string Id(string kind, string method) =>
        QaFramework.Fixture + kind + "." + method;

    // ---------------------------------------------------------------- A5

    [Theory]
    [InlineData("Kind05Block", "BlocksForEver")]
    [InlineData("Kind06BlockForeground", "BlocksWithAForegroundThread")]
    public void A5_a_test_that_will_not_stop_ends_the_run_with_code_4_and_every_unstarted_test_is_not_run(
        string kind,
        string method
    )
    {
        FixtureResult result = FixtureProcess.Run(
            [
                "--workers",
                "1",
                "--filter",
                kind,
                "--filter",
                "Kind10After",
                "--results",
                F("r.trx"),
                "--junit",
                F("r.xml"),
                "--journal",
                F("r.journal"),
            ],
            TimeSpan.FromSeconds(45)
        );

        Assert.Equal(4, result.ExitCode);
        Assert.True(
            result.Elapsed < TimeSpan.FromSeconds(16),
            $"the fixture took {result.Elapsed.TotalSeconds:F1} s (limit 1 s + 15 s)"
        );
        Assert.True(File.Exists(F("r.trx")));
        Assert.True(File.Exists(F("r.xml")));
        Dictionary<string, (string Outcome, string? Message, string? Output)> trx = QaFramework.Trx(
            F("r.trx")
        );
        Assert.Equal("Failed", trx[Id(kind, method)].Outcome);
        foreach (string after in AfterIds)
        {
            (string outcome, string? message, _) = trx[Id("Kind10After", after)];
            Assert.Equal("NotExecuted", outcome);
            Assert.Contains(Id(kind, method), message);
        }
        Assert.DoesNotContain(
            result.ErrorLines,
            line =>
                line.StartsWith("start ", StringComparison.Ordinal)
                && line.Contains("Kind10After", StringComparison.Ordinal)
        );
        Assert.Contains(result.ErrorLines, line => line == "start " + Id(kind, method));
    }

    // ---------------------------------------------------------------- A8

    [Fact]
    public void A8_a_journal_cut_by_fail_fast_rebuilds_into_a_report()
    {
        FixtureResult crashed = FixtureProcess.Run(
            [
                "--workers",
                "1",
                "--filter",
                "Kind01Pass",
                "--filter",
                "Kind07FailFast",
                "--filter",
                "Kind10After",
                "--results",
                F("never.trx"),
                "--journal",
                F("c.journal"),
            ],
            QaFramework.Limit
        );
        Assert.NotEqual(0, crashed.ExitCode);
        Assert.False(File.Exists(F("never.trx")));

        FixtureResult rebuilt = FixtureProcess.Run(
            ["--report-from", F("c.journal"), "--results", F("rebuilt.trx")],
            QaFramework.Limit
        );

        Assert.Equal(1, rebuilt.ExitCode);
        Dictionary<string, (string Outcome, string? Message, string? Output)> trx = QaFramework.Trx(
            F("rebuilt.trx")
        );
        foreach (string name in new[] { "First", "Second", "Third" })
            Assert.Equal("Passed", trx[Id("Kind01Pass", name)].Outcome);
        Assert.Equal("Failed", trx[Id("Kind07FailFast", "FailsFast")].Outcome);
        Assert.Contains(
            "the process ended while this test was running",
            trx[Id("Kind07FailFast", "FailsFast")].Message
        );
        foreach (string name in AfterIds)
            Assert.Equal("NotExecuted", trx[Id("Kind10After", name)].Outcome);
    }

    // ---------------------------------------------------------------- A39

    [Fact]
    public void A39_sigterm_in_the_middle_of_a_run_writes_the_reports_and_exits_4()
    {
        int sent = 0;
        FixtureResult result = FixtureProcess.Run(
            [
                "--workers",
                "1",
                "--filter",
                "Kind08Slow",
                "--filter",
                "Kind10After",
                "--results",
                F("t.trx"),
                "--junit",
                F("t.xml"),
                "--journal",
                F("t.journal"),
            ],
            QaFramework.Limit,
            (line, process) =>
            {
                if (
                    line.StartsWith("start ", StringComparison.Ordinal)
                    && line.Contains("Kind08Slow", StringComparison.Ordinal)
                    && Interlocked.Exchange(ref sent, 1) == 0
                )
                {
                    using Process kill = Process.Start(
                        "kill",
                        ["-TERM", process.Id.ToString(CultureInfo.InvariantCulture)]
                    )!;
                    kill.WaitForExit();
                }
            }
        );

        Assert.Equal(1, sent);
        Assert.Equal(4, result.ExitCode);
        Assert.True(File.Exists(F("t.trx")));
        Assert.True(File.Exists(F("t.xml")));
        Dictionary<string, (string Outcome, string? Message, string? Output)> trx = QaFramework.Trx(
            F("t.trx")
        );
        foreach (string name in AfterIds)
        {
            Assert.Equal("NotExecuted", trx[Id("Kind10After", name)].Outcome);
            Assert.Contains("the run was cancelled", trx[Id("Kind10After", name)].Message);
        }
    }

    // ---------------------------------------------------------------- A10

    [Fact]
    public async Task A10_list_prints_the_same_ids_in_the_same_order_each_time()
    {
        FwCase[] cases =
        [
            .. Enumerable.Range(0, 30).Select(i => QaFramework.Case($"L.C{(i * 7) % 30:D2}")),
        ];
        (int c1, string first, _) = await QaFramework.Host(["--list"], cases);
        (int c2, string second, _) = await QaFramework.Host(["--list"], cases);
        Assert.Equal(0, c1);
        Assert.Equal(0, c2);
        Assert.Equal(first, second);
        Assert.Equal(
            cases.Select(c => c.Id),
            first.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
        );

        string dll = Path.Combine(
            QaFramework.Root(),
            "tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll"
        );
        Assert.True(File.Exists(dll), "darkraise-core-tests is not built in Release");
        string Listing()
        {
            ProcessStartInfo start = new("dotnet")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(dll);
            start.ArgumentList.Add("--list");
            using Process process = Process.Start(start)!;
            Task<string> text = process.StandardOutput.ReadToEndAsync();
            Assert.True(process.WaitForExit(QaFramework.Limit));
            Assert.Equal(0, process.ExitCode);
            return text.Result;
        }
        string a = Listing();
        string b = Listing();
        Assert.Equal(a, b);
        string[] ids = a.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(ids.Length > 900, $"{ids.Length} ids");
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    // ---------------------------------------------------------------- A12

    [Fact]
    public async Task A12_ci_summary_reads_the_trx_and_the_junit_file_matches_it()
    {
        using CancellationTokenSource cancel = new();
        FwCase[] cases =
        [
            QaFramework.Case("Q.Pass1"),
            QaFramework.Case("Q.Pass2"),
            QaFramework.Case("Q.Fail", _ => throw new FwFailed("it failed")),
            QaFramework.Case("Q.Skip", skip: "skip reason"),
            QaFramework.Case(
                "Q.Cancel",
                _ =>
                {
                    cancel.Cancel();
                    return default;
                }
            ),
            QaFramework.Case("Q.NotRun1"),
            QaFramework.Case("Q.NotRun2"),
        ];
        string suite = Path.Combine(dir, "suite");
        Directory.CreateDirectory(suite);

        (int code, _, _) = await QaFramework.Host(
            ["--workers", "1", "--results", Path.Combine(suite, "r.trx"), "--junit", F("r.xml")],
            cases,
            cancel.Token
        );
        Assert.Equal(4, code);

        ProcessStartInfo start = new("python3")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(QaFramework.Root(), "tools/ci-summary.py"));
        start.ArgumentList.Add("--suite");
        start.ArgumentList.Add("qa=" + suite);
        using Process process = Process.Start(start)!;
        Task<string> text = process.StandardOutput.ReadToEndAsync();
        Assert.True(process.WaitForExit(QaFramework.Limit));
        Assert.Matches(@"\| qa \| 7 \| 3 \| 1 \| 3 \|", text.Result);

        XDocument junit = XDocument.Load(F("r.xml"));
        List<XElement> testcases = [.. junit.Descendants("testcase")];
        Assert.Equal(7, testcases.Count);
        Assert.Equal(1, testcases.Count(t => t.Element("failure") is not null));
        Assert.Equal(3, testcases.Count(t => t.Element("skipped") is not null));
        Assert.NotNull(
            testcases.Single(t => (string?)t.Attribute("name") == "Q.Fail").Element("failure")
        );
        Assert.NotNull(
            testcases.Single(t => (string?)t.Attribute("name") == "Q.Skip").Element("skipped")
        );
    }

    // ---------------------------------------------------------------- A14

    [Fact]
    public void A14_a_failed_equal_names_both_values_and_the_first_difference()
    {
        string number = Assert.Throws<FwAssertionFailed>(() => FwAssert.Equal(41, 42)).Message;
        Assert.Contains("41", number);
        Assert.Contains("42", number);

        string text = Assert
            .Throws<FwAssertionFailed>(() => FwAssert.Equal("hello world", "hello_world"))
            .Message;
        Assert.Contains("hello world", text);
        Assert.Contains("hello_world", text);
        Assert.Matches(@"\b5\b", text);

        string array = Assert
            .Throws<FwAssertionFailed>(() =>
                FwAssert.Equal(
                    new[] { 20, 21, 22, 23, 24, 25, 26, 27 },
                    new[] { 20, 21, 22, 23, 24, 25, 99, 27 }
                )
            )
            .Message;
        Assert.Contains("99", array);
        Assert.Matches(@"\b6\b", array);

        List<string> left = ["alpha", "beta", "gamma", "delta"];
        List<string> right = ["alpha", "beta", "gamma", "omega"];
        string list = Assert.Throws<FwAssertionFailed>(() => FwAssert.Equal(left, right)).Message;
        Assert.Contains("delta", list);
        Assert.Contains("omega", list);
        Assert.Matches(@"\b3\b", list);
    }

    // ---------------------------------------------------------------- A36

    [Fact]
    public void A36_the_aot_app_writes_a_journal_after_each_check_and_the_report_once_and_a_cut_journal_rebuilds()
    {
        string app = Path.Combine(AppContext.BaseDirectory, "darkraise-aot.dll");
        Assert.True(File.Exists(app), "darkraise-aot.dll is not beside the tests");
        string results = F("aot.trx");

        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in new[] { app, "--module", "IO", "--results", results })
            start.ArgumentList.Add(arg);
        using (Process process = Process.Start(start)!)
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            Assert.True(process.WaitForExit(QaFramework.Limit));
            Assert.Equal(0, process.ExitCode);
            Assert.Matches(@"result: \d+ passed", output.Result);
            Assert.Contains("start IO ", error.Result);
        }

        Assert.True(File.Exists(results));
        Assert.True(File.Exists(results + ".journal"));
        string[] journal = File.ReadAllText(results + ".journal")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int checks = journal.Count(l => l.StartsWith("case\t", StringComparison.Ordinal));
        Assert.True(checks >= 4, $"{checks} IO checks");
        Assert.Equal(checks, journal.Count(l => l.StartsWith("end\t", StringComparison.Ordinal)));
        Dictionary<string, (string Outcome, string? Message, string? Output)> whole =
            QaFramework.Trx(results);
        Assert.Equal(checks, whole.Count);

        // A run cut in the middle of its third check: the journal ends with that check's start line.
        List<string> cut = [];
        int started = 0;
        foreach (string line in journal)
        {
            cut.Add(line);
            if (line.StartsWith("start\t", StringComparison.Ordinal) && ++started == 3)
                break;
        }
        File.WriteAllText(F("cut.journal"), string.Join('\n', cut) + "\n");
        FixtureResult rebuilt = FixtureProcess.Run(
            ["--report-from", F("cut.journal"), "--results", F("cut.trx")],
            QaFramework.Limit
        );

        Assert.Equal(1, rebuilt.ExitCode);
        Dictionary<string, (string Outcome, string? Message, string? Output)> trx = QaFramework.Trx(
            F("cut.trx")
        );
        string[] order =
        [
            .. journal
                .Where(l => l.StartsWith("case\t", StringComparison.Ordinal))
                .Select(l => l.Split('\t')[1]),
        ];
        Assert.Equal(whole[order[0]].Outcome, trx[order[0]].Outcome);
        Assert.Equal(whole[order[1]].Outcome, trx[order[1]].Outcome);
        Assert.Equal("Failed", trx[order[2]].Outcome);
        Assert.Contains("the process ended while this test was running", trx[order[2]].Message);
        Assert.All(order.Skip(3), id => Assert.Equal("NotExecuted", trx[id].Outcome));
    }

    [Fact]
    public void A24_darkraise_aot_prints_the_pass_fail_start_and_result_lines_of_its_readme()
    {
        Check[] checks =
        [
            new("Qa", "ok", _ => { }),
            new("Qa", "plain", _ => throw new CheckFailedException("bad thing")),
            new("Qa", "other", _ => throw new InvalidOperationException("oops")),
        ];
        StringWriter output = new();
        StringWriter error = new();

        int code = CheckHost.Run(["--module", "Qa", "--minimum-expected-checks", "3"], checks, AotPlatform.Current(), output, error, () => DateTimeOffset.UtcNow);

        Assert.Equal(1, code);
        string[] lines = output.ToString().Replace("\r\n", "\n").Split('\n');
        Assert.Matches(@"^pass Qa ok \d+\.\d\d s$", lines.Single(l => l.StartsWith("pass ", StringComparison.Ordinal)));
        int plain = Array.FindIndex(lines, l => l.StartsWith("FAIL Qa plain ", StringComparison.Ordinal));
        Assert.True(plain >= 0);
        Assert.Matches(@"^FAIL Qa plain \d+\.\d\d s$", lines[plain]);
        Assert.Equal("  bad thing", lines[plain + 1]);
        int other = Array.FindIndex(lines, l => l.StartsWith("FAIL Qa other ", StringComparison.Ordinal));
        Assert.Equal("  InvalidOperationException: oops", lines[other + 1]);
        Assert.Contains("result: 1 passed, 2 failed", lines);
        Assert.Equal(["start Qa ok", "start Qa plain", "start Qa other"], error.ToString().Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.StartsWith("start ", StringComparison.Ordinal)));

        StringWriter shortOutput = new();
        int few = CheckHost.Run(["--minimum-expected-checks", "9"], [checks[0]], AotPlatform.Current(), shortOutput, new StringWriter(), () => DateTimeOffset.UtcNow);
        Assert.Equal(1, few);
        Assert.Equal(2, CheckHost.Run(["--nonsense"], [checks[0]], AotPlatform.Current(), new StringWriter(), new StringWriter(), () => DateTimeOffset.UtcNow));
    }

    [Fact]
    public void A36_in_process_the_report_does_not_exist_while_the_run_goes_on_and_the_journal_grows()
    {
        string results = F("inproc.trx");
        List<string> seen = [];
        Check Probe(string name) =>
            new(
                "Qa",
                name,
                _ =>
                {
                    string journal = results + ".journal";
                    seen.Add(
                        $"{name}: report={File.Exists(results)} journal={(File.Exists(journal) ? File.ReadAllText(journal) : "")}"
                    );
                }
            );

        int code = CheckHost.Run(
            ["--results", results],
            [Probe("a"), Probe("b"), Probe("c")],
            AotPlatform.Current(),
            new StringWriter(),
            new StringWriter(),
            () => DateTimeOffset.UtcNow
        );

        Assert.Equal(0, code);
        Assert.All(seen, entry => Assert.Contains("report=False", entry));
        Assert.EndsWith("\n", File.ReadAllText(results + ".journal"));
        Assert.Contains("end\tQa a\tPassed", seen[1]);
        Assert.Contains("end\tQa b\tPassed", seen[2]);
        Assert.True(File.Exists(results));
        Assert.Equal(3, QaFramework.Trx(results).Count);
    }
}
public sealed class TestingFrameworkGeneratorAcceptanceTests
{
    private const string Mapping = """
        namespace Qa;

        public class Facts
        {
            [Fact] public void One() { }
            [Fact(Skip = "static reason", DisplayName = "named")] public void Two() { }
            [Fact(Timeout = 2500)] public void Three() { }
        }

        public class Rows
        {
            public static TheoryData<int, string> Typed => new() { { 1, "a" }, { 2, "b" } };
            public static IEnumerable<object?[]> Plain => new[] { new object?[] { 3, "c" } };

            [Theory] [InlineData(10, "x")] [InlineData(11, "y")] public void Inline(int n, string s) { }
            [Theory] [MemberData(nameof(Typed))] public void Member(int n, string s) { }
            [Theory] [MemberData(nameof(Plain))] public void PlainMember(int n, string s) { }
        }

        [Trait("Area", "one")]
        public class Traits
        {
            [Trait("Speed", "fast")] [Fact] public void T() { }
        }

        public sealed class TagAttribute : Attribute, ITraitAttribute
        {
            public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Tag", "custom")];
        }

        [Tag]
        public class Tagged
        {
            [Fact] public void T() { }
        }

        public sealed class LaterSkipFactAttribute : FactAttribute
        {
            public LaterSkipFactAttribute() { Skip = "computed at run time"; }
        }

        public class Computed
        {
            [LaterSkipFact] public void T() { }
        }

        [Collection("Shared")] public class CollA { [Fact] public void T() { } }
        [Collection("Shared")] public class CollB { [Fact] public void T() { } }
        [CollectionDefinition("Alone", DisableParallelization = true)] public class AloneDefinition { }
        [Collection("Alone")] public class AloneTests { [Fact] public void T() { } }

        public abstract class Base { [Fact] public void Inherited() { } }
        public class Child1 : Base { [Fact] public void Own() { } }
        public class Child2 : Base { }
        """;

    private static GeneratorRun Run(string source) =>
        GeneratorHarness.Run(OutputKind.ConsoleApplication, source);

    [Fact]
    public void A16_every_row_of_the_mapping_table_becomes_the_expected_cases()
    {
        GeneratorRun run = Run(Mapping);
        List<FwCase> cases = run.Cases!;
        FwCase Get(string id) => cases.Single(c => c.Id == id);

        Assert.Empty(run.Errors);
        Assert.Equal("Qa.Facts", Get("Qa.Facts.One").Group);
        Assert.Null(Get("Qa.Facts.One").Skip);
        Assert.Equal("static reason", Get("Qa.Facts.Two").Skip);
        Assert.Equal("named", Get("Qa.Facts.Two").DisplayName);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), Get("Qa.Facts.Three").Timeout);

        Assert.Equal(
            ["Qa.Rows.Inline[0]", "Qa.Rows.Inline[1]"],
            cases
                .Where(c => c.Id.StartsWith("Qa.Rows.Inline[", StringComparison.Ordinal))
                .Select(c => c.Id)
        );
        Assert.Contains("10", Get("Qa.Rows.Inline[0]").DisplayName);
        Assert.Contains("11", Get("Qa.Rows.Inline[1]").DisplayName);
        Assert.Equal(
            ["Qa.Rows.Member[0]", "Qa.Rows.Member[1]"],
            cases
                .Where(c => c.Id.StartsWith("Qa.Rows.Member[", StringComparison.Ordinal))
                .Select(c => c.Id)
        );
        Assert.Single(cases, c => c.Id == "Qa.Rows.PlainMember[0]");

        Assert.Contains(new KeyValuePair<string, string>("Area", "one"), Get("Qa.Traits.T").Traits);
        Assert.Contains(
            new KeyValuePair<string, string>("Speed", "fast"),
            Get("Qa.Traits.T").Traits
        );
        Assert.Contains(
            new KeyValuePair<string, string>("Tag", "custom"),
            Get("Qa.Tagged.T").Traits
        );
        Assert.Equal("computed at run time", Get("Qa.Computed.T").Skip);

        Assert.Equal(["Shared"], Get("Qa.CollA.T").Resources);
        Assert.Equal(["Shared"], Get("Qa.CollB.T").Resources);
        Assert.False(Get("Qa.CollA.T").RunsAlone);
        Assert.True(Get("Qa.AloneTests.T").RunsAlone);
        Assert.False(Get("Qa.Facts.One").RunsAlone);

        Assert.Equal(
            ["Qa.Child1.Inherited", "Qa.Child1.Own", "Qa.Child2.Inherited"],
            cases
                .Where(c => c.Id.StartsWith("Qa.Child", StringComparison.Ordinal))
                .Select(c => c.Id)
        );
        Assert.DoesNotContain(cases, c => c.Id.StartsWith("Qa.Base.", StringComparison.Ordinal));

        string[] classes = [.. cases.Select(c => c.Id[..c.Id.LastIndexOf('.')].Split('[')[0])];
        Assert.Equal(classes.Order(StringComparer.Ordinal), classes);
        Assert.Equal(cases.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count(), cases.Count);
        Assert.Contains(
            run.GeneratedSources,
            s => s.Text.Contains("Main", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A17_each_unsupported_shape_is_a_compile_error_with_a_drtest_id()
    {
        (string Id, string Body)[] shapes =
        [
            ("DRTEST001", "public class C { [Fact] public void M<T>() { } }"),
            ("DRTEST002", "public class C<T> { [Fact] public void M() { } }"),
            (
                "DRTEST003",
                "public class C { [Theory] [InlineData(1)] public void M(params int[] v) { } }"
            ),
            (
                "DRTEST004",
                "public class C { [Fact] public async void M() { await Task.Yield(); } }"
            ),
            ("DRTEST005", "public class C { [Fact] private void M() { } }"),
            ("DRTEST005", "public class O { private class C { [Fact] public void M() { } } }"),
            ("DRTEST006", "public class C { public C(int x) { } [Fact] public void M() { } }"),
            (
                "DRTEST007",
                "public class C { [Fact] public void M() { } [Theory] [InlineData(1)] public void M(int x) { } }"
            ),
            ("DRTEST008", "public class C { [Theory] public void M(int x) { } }"),
            (
                "DRTEST009",
                "public class C { [Theory] [InlineData(1, 2)] public void M(int x) { } }"
            ),
            (
                "DRTEST009",
                "public class C { [Theory] [InlineData(\"text\")] public void M(int x) { } }"
            ),
            (
                "DRTEST010",
                "public class C { [Theory] [MemberData(\"Missing\")] public void M(int x) { } }"
            ),
            (
                "DRTEST010",
                "public class C { public IEnumerable<object[]> D => []; [Theory] [MemberData(nameof(D))] public void M(int x) { } }"
            ),
            (
                "DRTEST010",
                "public class C { public static int D => 1; [Theory] [MemberData(nameof(D))] public void M(int x) { } }"
            ),
            ("DRTEST011", "public class C { [Fact] public int M() => 1; }"),
            ("DRTEST012", "public class C { [Fact] public void M(int x) { } }"),
        ];
        List<string> problems = [];
        foreach ((string id, string body) in shapes)
        {
            try
            {
                GeneratorRun run = Run("namespace Qa;\n" + body);
                if (
                    !run.GeneratorDiagnostics.Any(d =>
                        d.Id == id && d.Severity == DiagnosticSeverity.Error
                    )
                )
                    problems.Add(
                        $"{id}: not reported as an error for {body} (got {string.Join(",", run.GeneratorDiagnostics.Select(d => d.Id))})"
                    );
            }
            catch (InvalidOperationException problem)
            {
                problems.Add($"{id}: {problem.Message} for {body}");
            }
        }
        Assert.Empty(problems);

        GeneratorRun unknownProperty = Run(
            "namespace Qa;\n[CollectionDefinition(\"X\", Bogus = true)] public class D { }"
        );
        Assert.NotEmpty(unknownProperty.Errors);
    }

    [Fact]
    public void A18_the_generator_emits_nothing_for_xunit_attributes_and_the_xunit_project_builds_on_its_own_entry_point()
    {
        GeneratorRun run = GeneratorHarness.RunWith(
            new Darkraise.Testing.Generators.TestRegistryGenerator(),
            "Xunit",
            OutputKind.DynamicallyLinkedLibrary,
            "namespace Qa;\npublic class C { [Fact] public void M() { } [Theory] [InlineData(1)] public void T(int x) { } }"
        );
        Assert.Empty(run.GeneratedSources);
        Assert.Empty(run.GeneratorDiagnostics);
        Assert.Null(run.Cases);

        System.Reflection.Assembly self = typeof(TestingFrameworkGeneratorAcceptanceTests).Assembly;
        Assert.Null(self.GetType("DarkraiseTestRegistry"));
        Assert.NotNull(self.EntryPoint);
        Assert.DoesNotContain(
            "Darkraise.Testing",
            self.EntryPoint.ToString() + self.EntryPoint.DeclaringType
        );

        XDocument project = XDocument.Load(
            Path.Combine(QaFramework.Root(), "tests/Darkraise.Tests/Darkraise.Tests.csproj")
        );
        IEnumerable<XElement> generator = project
            .Descendants("ProjectReference")
            .Where(r =>
                ((string?)r.Attribute("Include") ?? "").Contains(
                    "Darkraise.Testing.Generators",
                    StringComparison.Ordinal
                )
            );
        Assert.All(generator, r => Assert.Null(r.Attribute("OutputItemType")));
    }

    [Fact]
    public async Task A19_a_new_instance_per_case_with_init_method_and_dispose_in_order_even_after_a_failure()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.ConsoleApplication,
            """
            namespace Qa;

            public class Life : IAsyncLifetime
            {
                private static int created;
                private readonly int id = Interlocked.Increment(ref created);

                public ValueTask InitializeAsync() { Log.Add("init " + id); return default; }

                [Fact] public void Passes() { Log.Add("run " + id); }

                [Fact] public void Fails() { Log.Add("run " + id); throw new InvalidOperationException("x"); }

                public ValueTask DisposeAsync() { Log.Add("dispose " + id); return default; }
            }

            public class Plain : IDisposable
            {
                private static int made;
                private readonly int id = Interlocked.Increment(ref made);

                [Fact] public void A() { Log.Add("plain run " + id); }
                [Fact] public void B() { Log.Add("plain run " + id); }

                public void Dispose() { Log.Add("plain dispose " + id); }
            }
            """
        );

        FwSummary summary = await FwRunner.RunAsync(
            run.Cases!,
            new FwOptions { Workers = 1 },
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            default
        );

        Assert.Equal(
            [
                "init 1",
                "run 1",
                "dispose 1",
                "init 2",
                "run 2",
                "dispose 2",
                "plain run 1",
                "plain dispose 1",
                "plain run 2",
                "plain dispose 2",
            ],
            run.Log
        );
        Assert.Equal(
            FwOutcome.Failed,
            summary.Results.Single(r => r.Case.Id == "Qa.Life.Fails").Outcome
        );
        Assert.Equal(
            FwOutcome.Passed,
            summary.Results.Single(r => r.Case.Id == "Qa.Life.Passes").Outcome
        );
    }
}

public sealed class TestingFrameworkAssertionAcceptanceTests
{
    // ---------------------------------------------------------------- A32

    [Fact]
    public void A32_every_core_test_call_site_binds_to_the_same_parameter_list_under_both_frameworks()
    {
        IReadOnlyList<(string Path, string Text)> sources =
            Darkraise.Tests.Testing.Census.SliceSources.Read();
        Assert.NotEmpty(sources);
        Regex xunitUsing = new(@"^\s*using Xunit;\s*$", RegexOptions.Multiline);

        Microsoft.CodeAnalysis.CSharp.CSharpCompilation xunit =
            Darkraise.Tests.Testing.Census.CallSiteCensus.Compile(
                "darkraise-core-tests",
                sources,
                ["Xunit"]
            );
        Microsoft.CodeAnalysis.CSharp.CSharpCompilation framework =
            Darkraise.Tests.Testing.Census.CallSiteCensus.Compile(
                "darkraise-core-tests",
                [.. sources.Select(s => (s.Path, xunitUsing.Replace(s.Text, "")))],
                ["Darkraise.Testing"]
            );
        IReadOnlyList<Darkraise.Tests.Testing.Census.CallSite> before =
            Darkraise.Tests.Testing.Census.CallSiteCensus.Sites(xunit, "Xunit");
        IReadOnlyList<Darkraise.Tests.Testing.Census.CallSite> after =
            Darkraise.Tests.Testing.Census.CallSiteCensus.Sites(framework, "Darkraise.Testing");

        Assert.True(before.Count > 1000, $"{before.Count} call sites");
        Assert.Equal(before.Count, after.Count);
        List<string> different = [];
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].Path != after[i].Path || before[i].Signature != after[i].Signature)
                different.Add(
                    $"{before[i].Path}#{before[i].Ordinal}: {before[i].Signature} vs {after[i].Signature}"
                );
        }
        Assert.Empty(different);
    }

    // ---------------------------------------------------------------- A13 (a differential table over the main overload families)

    private static void Agree(List<string> disagreements, string name, Action xunit, Action framework, bool expectPass)
    {
        Exception? x = Record.Exception(xunit);
        Exception? f = Record.Exception(framework);
        if ((x is null) != expectPass)
            disagreements.Add($"{name}: xUnit {(x is null ? "passed" : "failed")}, the table expected {(expectPass ? "pass" : "fail")} (a bad row)");
        if ((f is null) != (x is null))
            disagreements.Add($"{name}: xUnit {(x is null ? "passed" : "failed")} but the framework {(f is null ? "passed" : "failed: " + f.Message.ReplaceLineEndings(" | "))}");
    }

    [Fact]
    public void A13_the_framework_and_xunit_agree_on_pass_and_fail_for_the_main_overloads()
    {
        int[] a = [1, 2, 3];
        int[] same = [1, 2, 3];
        int[] other = [1, 2, 4];
        List<int> list = [1, 2, 3];
        object o = new();
        HashSet<int> set = [1, 2, 3];
        SortedSet<int> sorted = [1, 2, 3];
        IReadOnlySet<int> readOnly = set;
        Action throwsInvalid = () => throw new InvalidOperationException();
        Action throwsArgument = () => throw new ArgumentNullException("x");
        Func<object> funcThrows = () => throw new InvalidOperationException();
        Func<Task> asyncThrows = () => Task.FromException(new InvalidOperationException());
        Func<Task> asyncOk = () => Task.CompletedTask;

        (string, Action, Action, bool)[] table =
        [
            ("Equal<T>(T,T) ints pass", () => Assert.Equal(5, 5), () => FwAssert.Equal(5, 5), true),
            (
                "Equal<T>(T,T) ints fail",
                () => Assert.Equal(5, 6),
                () => FwAssert.Equal(5, 6),
                false
            ),
            (
                "Equal(string,string) pass",
                () => Assert.Equal("a", "a"),
                () => FwAssert.Equal("a", "a"),
                true
            ),
            (
                "Equal(string,string) case",
                () => Assert.Equal("a", "A"),
                () => FwAssert.Equal("a", "A"),
                false
            ),
            (
                "Equal(string,string,bool x4) ignore case",
                () => Assert.Equal("a", "A", true, false, false, false),
                () => FwAssert.Equal("a", "A", true, false, false, false),
                true
            ),
            (
                "Equal(string,string,bool x4) different",
                () => Assert.Equal("a", "B", true, false, false, false),
                () => FwAssert.Equal("a", "B", true, false, false, false),
                false
            ),
            (
                "Equal(T[],T[]) pass",
                () => Assert.Equal(a, same),
                () => FwAssert.Equal(a, same),
                true
            ),
            (
                "Equal(T[],T[]) fail",
                () => Assert.Equal(a, other),
                () => FwAssert.Equal(a, other),
                false
            ),
            (
                "Equal(IEnumerable,IEnumerable) pass",
                () => Assert.Equal(list, same.AsEnumerable()),
                () => FwAssert.Equal(list, same.AsEnumerable()),
                true
            ),
            (
                "Equal(IEnumerable,IEnumerable) fail",
                () => Assert.Equal(list, other.AsEnumerable()),
                () => FwAssert.Equal(list, other.AsEnumerable()),
                false
            ),
            (
                "Equal(ReadOnlySpan,T[]) pass",
                () => Assert.Equal((ReadOnlySpan<int>)a, same),
                () => FwAssert.Equal((ReadOnlySpan<int>)a, same),
                true
            ),
            (
                "Equal(ReadOnlySpan,T[]) fail",
                () => Assert.Equal((ReadOnlySpan<int>)a, other),
                () => FwAssert.Equal((ReadOnlySpan<int>)a, other),
                false
            ),
            (
                "Equal(double,double,int) pass",
                () => Assert.Equal(1.2341, 1.2343, 3),
                () => FwAssert.Equal(1.2341, 1.2343, 3),
                true
            ),
            (
                "Equal(double,double,int) fail",
                () => Assert.Equal(1.2345, 1.2355, 3),
                () => FwAssert.Equal(1.2345, 1.2355, 3),
                false
            ),
            (
                "Equal(double,double,double) pass",
                () => Assert.Equal(1.0, 1.05, 0.1),
                () => FwAssert.Equal(1.0, 1.05, 0.1),
                true
            ),
            (
                "Equal(double,double,double) fail",
                () => Assert.Equal(1.0, 1.5, 0.1),
                () => FwAssert.Equal(1.0, 1.5, 0.1),
                false
            ),
            (
                "Equal(float,float,int) fail",
                () => Assert.Equal(1.5f, 1.6f, 2),
                () => FwAssert.Equal(1.5f, 1.6f, 2),
                false
            ),
            (
                "Equal(float,float,float) pass",
                () => Assert.Equal(1.5f, 1.55f, 0.1f),
                () => FwAssert.Equal(1.5f, 1.55f, 0.1f),
                true
            ),
            (
                "Equal(DateTime,DateTime) pass",
                () => Assert.Equal(new DateTime(2020, 1, 1), new DateTime(2020, 1, 1)),
                () => FwAssert.Equal(new DateTime(2020, 1, 1), new DateTime(2020, 1, 1)),
                true
            ),
            (
                "Equal(DateTime,DateTime) fail",
                () => Assert.Equal(new DateTime(2020, 1, 1), new DateTime(2020, 1, 2)),
                () => FwAssert.Equal(new DateTime(2020, 1, 1), new DateTime(2020, 1, 2)),
                false
            ),
            (
                "Equal(DateTimeOffset) fail",
                () =>
                    Assert.Equal(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(1)),
                () =>
                    FwAssert.Equal(
                        DateTimeOffset.UnixEpoch,
                        DateTimeOffset.UnixEpoch.AddSeconds(1)
                    ),
                false
            ),
            (
                "Equal(T,T,comparer) pass",
                () => Assert.Equal("a", "A", StringComparer.OrdinalIgnoreCase),
                () => FwAssert.Equal("a", "A", StringComparer.OrdinalIgnoreCase),
                true
            ),
            (
                "Equal(T,T,comparer) fail",
                () => Assert.Equal("a", "B", StringComparer.OrdinalIgnoreCase),
                () => FwAssert.Equal("a", "B", StringComparer.OrdinalIgnoreCase),
                false
            ),
            (
                "Equal nested sequences pass",
                () =>
                    Assert.Equal(
                        new[] { new[] { 1 }, new[] { 2 } },
                        new[] { new[] { 1 }, new[] { 2 } }
                    ),
                () =>
                    FwAssert.Equal(
                        new[] { new[] { 1 }, new[] { 2 } },
                        new[] { new[] { 1 }, new[] { 2 } }
                    ),
                true
            ),
            (
                "Equal nested sequences fail",
                () =>
                    Assert.Equal(
                        new[] { new[] { 1 }, new[] { 2 } },
                        new[] { new[] { 1 }, new[] { 3 } }
                    ),
                () =>
                    FwAssert.Equal(
                        new[] { new[] { 1 }, new[] { 2 } },
                        new[] { new[] { 1 }, new[] { 3 } }
                    ),
                false
            ),
            (
                "Equal sets pass in any order",
                () => Assert.Equal(new HashSet<int> { 1, 2 }, new HashSet<int> { 2, 1 }),
                () => FwAssert.Equal(new HashSet<int> { 1, 2 }, new HashSet<int> { 2, 1 }),
                true
            ),
            (
                "Equal sets fail",
                () => Assert.Equal(new HashSet<int> { 1, 2 }, new HashSet<int> { 2, 3 }),
                () => FwAssert.Equal(new HashSet<int> { 1, 2 }, new HashSet<int> { 2, 3 }),
                false
            ),
            (
                "Equal dictionaries pass in any order",
                () =>
                    Assert.Equal(
                        new Dictionary<int, int> { [1] = 1, [2] = 2 },
                        new Dictionary<int, int> { [2] = 2, [1] = 1 }
                    ),
                () =>
                    FwAssert.Equal(
                        new Dictionary<int, int> { [1] = 1, [2] = 2 },
                        new Dictionary<int, int> { [2] = 2, [1] = 1 }
                    ),
                true
            ),
            (
                "Equal dictionaries fail",
                () =>
                    Assert.Equal(
                        new Dictionary<int, int> { [1] = 1 },
                        new Dictionary<int, int> { [1] = 2 }
                    ),
                () =>
                    FwAssert.Equal(
                        new Dictionary<int, int> { [1] = 1 },
                        new Dictionary<int, int> { [1] = 2 }
                    ),
                false
            ),
            ("NotEqual<T> pass", () => Assert.NotEqual(1, 2), () => FwAssert.NotEqual(1, 2), true),
            ("NotEqual<T> fail", () => Assert.NotEqual(1, 1), () => FwAssert.NotEqual(1, 1), false),
            (
                "NotEqual(T[],T[]) pass",
                () => Assert.NotEqual(a, other),
                () => FwAssert.NotEqual(a, other),
                true
            ),
            (
                "NotEqual(T[],T[]) fail",
                () => Assert.NotEqual(a, same),
                () => FwAssert.NotEqual(a, same),
                false
            ),
            (
                "NotEqual lists with equal contents fail",
                () => Assert.NotEqual(list, new List<int> { 1, 2, 3 }),
                () => FwAssert.NotEqual(list, new List<int> { 1, 2, 3 }),
                false
            ),
            ("True pass", () => Assert.True(true), () => FwAssert.True(true), true),
            ("True fail", () => Assert.True(false), () => FwAssert.True(false), false),
            (
                "True(bool,string) fail",
                () => Assert.True(false, "m"),
                () => FwAssert.True(false, "m"),
                false
            ),
            (
                "True(bool?) null fails",
                () => Assert.True((bool?)null),
                () => FwAssert.True((bool?)null),
                false
            ),
            ("False pass", () => Assert.False(false), () => FwAssert.False(false), true),
            ("False fail", () => Assert.False(true), () => FwAssert.False(true), false),
            (
                "False(bool?) pass",
                () => Assert.False((bool?)false),
                () => FwAssert.False((bool?)false),
                true
            ),
            ("Null pass", () => Assert.Null(null), () => FwAssert.Null(null), true),
            ("Null fail", () => Assert.Null(o), () => FwAssert.Null(o), false),
            (
                "Null<T>(T?) pass",
                () => Assert.Null((int?)null),
                () => FwAssert.Null((int?)null),
                true
            ),
            ("Null<T>(T?) fail", () => Assert.Null((int?)3), () => FwAssert.Null((int?)3), false),
            ("NotNull pass", () => Assert.NotNull(o), () => FwAssert.NotNull(o), true),
            ("NotNull fail", () => Assert.NotNull(null), () => FwAssert.NotNull(null), false),
            (
                "NotNull<T>(T?) pass",
                () => Assert.NotNull((int?)3),
                () => FwAssert.NotNull((int?)3),
                true
            ),
            ("Same pass", () => Assert.Same(o, o), () => FwAssert.Same(o, o), true),
            (
                "Same fail",
                () => Assert.Same(o, new object()),
                () => FwAssert.Same(o, new object()),
                false
            ),
            (
                "NotSame pass",
                () => Assert.NotSame(o, new object()),
                () => FwAssert.NotSame(o, new object()),
                true
            ),
            ("NotSame fail", () => Assert.NotSame(o, o), () => FwAssert.NotSame(o, o), false),
            (
                "Contains(string,string) pass",
                () => Assert.Contains("ell", "hello"),
                () => FwAssert.Contains("ell", "hello"),
                true
            ),
            (
                "Contains(string,string) fail",
                () => Assert.Contains("ELL", "hello"),
                () => FwAssert.Contains("ELL", "hello"),
                false
            ),
            (
                "Contains(string,string,cmp) pass",
                () => Assert.Contains("ELL", "hello", StringComparison.OrdinalIgnoreCase),
                () => FwAssert.Contains("ELL", "hello", StringComparison.OrdinalIgnoreCase),
                true
            ),
            (
                "Contains(string,string,cmp) fail",
                () => Assert.Contains("xyz", "hello", StringComparison.OrdinalIgnoreCase),
                () => FwAssert.Contains("xyz", "hello", StringComparison.OrdinalIgnoreCase),
                false
            ),
            (
                "Contains<T>(T,IEnumerable) pass",
                () => Assert.Contains(2, list),
                () => FwAssert.Contains(2, list),
                true
            ),
            (
                "Contains<T>(T,IEnumerable) fail",
                () => Assert.Contains(9, list),
                () => FwAssert.Contains(9, list),
                false
            ),
            (
                "Contains<T>(IEnumerable,Predicate) pass",
                () => Assert.Contains(list, x => x == 3),
                () => FwAssert.Contains(list, x => x == 3),
                true
            ),
            (
                "Contains<T>(IEnumerable,Predicate) fail",
                () => Assert.Contains(list, x => x == 9),
                () => FwAssert.Contains(list, x => x == 9),
                false
            ),
            (
                "Contains<T>(T,HashSet) pass",
                () => Assert.Contains(2, set),
                () => FwAssert.Contains(2, set),
                true
            ),
            (
                "Contains<T>(T,HashSet) fail",
                () => Assert.Contains(9, set),
                () => FwAssert.Contains(9, set),
                false
            ),
            (
                "Contains<T>(T,SortedSet) fail",
                () => Assert.Contains(9, sorted),
                () => FwAssert.Contains(9, sorted),
                false
            ),
            (
                "Contains<T>(T,IReadOnlySet) pass",
                () => Assert.Contains(2, readOnly),
                () => FwAssert.Contains(2, readOnly),
                true
            ),
            (
                "DoesNotContain(string,string) pass",
                () => Assert.DoesNotContain("xyz", "hello"),
                () => FwAssert.DoesNotContain("xyz", "hello"),
                true
            ),
            (
                "DoesNotContain(string,string) fail",
                () => Assert.DoesNotContain("ell", "hello"),
                () => FwAssert.DoesNotContain("ell", "hello"),
                false
            ),
            (
                "DoesNotContain(string,string,cmp) fail",
                () => Assert.DoesNotContain("ELL", "hello", StringComparison.OrdinalIgnoreCase),
                () => FwAssert.DoesNotContain("ELL", "hello", StringComparison.OrdinalIgnoreCase),
                false
            ),
            (
                "DoesNotContain<T> pass",
                () => Assert.DoesNotContain(9, list),
                () => FwAssert.DoesNotContain(9, list),
                true
            ),
            (
                "DoesNotContain<T> fail",
                () => Assert.DoesNotContain(2, list),
                () => FwAssert.DoesNotContain(2, list),
                false
            ),
            (
                "DoesNotContain(Predicate) fail",
                () => Assert.DoesNotContain(list, x => x == 2),
                () => FwAssert.DoesNotContain(list, x => x == 2),
                false
            ),
            (
                "DoesNotContain(T,HashSet) pass",
                () => Assert.DoesNotContain(9, set),
                () => FwAssert.DoesNotContain(9, set),
                true
            ),
            (
                "DoesNotContain(T,IReadOnlySet) fail",
                () => Assert.DoesNotContain(2, readOnly),
                () => FwAssert.DoesNotContain(2, readOnly),
                false
            ),
            (
                "Single pass",
                () => Assert.Single(new[] { 7 }),
                () => FwAssert.Single(new[] { 7 }),
                true
            ),
            ("Single fail two", () => Assert.Single(list), () => FwAssert.Single(list), false),
            (
                "Single fail none",
                () => Assert.Single(Array.Empty<int>()),
                () => FwAssert.Single(Array.Empty<int>()),
                false
            ),
            (
                "Single(Predicate) pass",
                () => Assert.Single(list, x => x == 2),
                () => FwAssert.Single(list, x => x == 2),
                true
            ),
            (
                "Single(Predicate) fail",
                () => Assert.Single(list, x => x > 1),
                () => FwAssert.Single(list, x => x > 1),
                false
            ),
            (
                "Empty(IEnumerable) pass",
                () => Assert.Empty(Array.Empty<int>()),
                () => FwAssert.Empty(Array.Empty<int>()),
                true
            ),
            (
                "Empty(IEnumerable) fail",
                () => Assert.Empty(list),
                () => FwAssert.Empty(list),
                false
            ),
            ("Empty(string) pass", () => Assert.Empty(""), () => FwAssert.Empty(""), true),
            ("Empty(string) fail", () => Assert.Empty("x"), () => FwAssert.Empty("x"), false),
            ("NotEmpty pass", () => Assert.NotEmpty(list), () => FwAssert.NotEmpty(list), true),
            (
                "NotEmpty fail",
                () => Assert.NotEmpty(Array.Empty<int>()),
                () => FwAssert.NotEmpty(Array.Empty<int>()),
                false
            ),
            (
                "All pass",
                () => Assert.All(list, x => Assert.True(x > 0)),
                () => FwAssert.All(list, x => FwAssert.True(x > 0)),
                true
            ),
            (
                "All fail",
                () => Assert.All(list, x => Assert.True(x > 1)),
                () => FwAssert.All(list, x => FwAssert.True(x > 1)),
                false
            ),
            (
                "Collection pass",
                () =>
                    Assert.Collection(
                        list,
                        x => Assert.Equal(1, x),
                        x => Assert.Equal(2, x),
                        x => Assert.Equal(3, x)
                    ),
                () =>
                    FwAssert.Collection(
                        list,
                        x => FwAssert.Equal(1, x),
                        x => FwAssert.Equal(2, x),
                        x => FwAssert.Equal(3, x)
                    ),
                true
            ),
            (
                "Collection fail count",
                () => Assert.Collection(list, x => Assert.Equal(1, x)),
                () => FwAssert.Collection(list, x => FwAssert.Equal(1, x)),
                false
            ),
            (
                "Collection fail element",
                () => Assert.Collection(list, x => Assert.Equal(9, x), x => { }, x => { }),
                () => FwAssert.Collection(list, x => FwAssert.Equal(9, x), x => { }, x => { }),
                false
            ),
            ("InRange pass", () => Assert.InRange(5, 1, 9), () => FwAssert.InRange(5, 1, 9), true),
            (
                "InRange fail",
                () => Assert.InRange(10, 1, 9),
                () => FwAssert.InRange(10, 1, 9),
                false
            ),
            (
                "InRange boundary pass",
                () => Assert.InRange(9, 1, 9),
                () => FwAssert.InRange(9, 1, 9),
                true
            ),
            (
                "NotInRange pass",
                () => Assert.NotInRange(10, 1, 9),
                () => FwAssert.NotInRange(10, 1, 9),
                true
            ),
            (
                "NotInRange fail",
                () => Assert.NotInRange(5, 1, 9),
                () => FwAssert.NotInRange(5, 1, 9),
                false
            ),
            (
                "StartsWith pass",
                () => Assert.StartsWith("he", "hello"),
                () => FwAssert.StartsWith("he", "hello"),
                true
            ),
            (
                "StartsWith fail",
                () => Assert.StartsWith("HE", "hello"),
                () => FwAssert.StartsWith("HE", "hello"),
                false
            ),
            (
                "StartsWith(cmp) pass",
                () => Assert.StartsWith("HE", "hello", StringComparison.OrdinalIgnoreCase),
                () => FwAssert.StartsWith("HE", "hello", StringComparison.OrdinalIgnoreCase),
                true
            ),
            (
                "EndsWith pass",
                () => Assert.EndsWith("lo", "hello"),
                () => FwAssert.EndsWith("lo", "hello"),
                true
            ),
            (
                "EndsWith fail",
                () => Assert.EndsWith("LO", "hello"),
                () => FwAssert.EndsWith("LO", "hello"),
                false
            ),
            (
                "EndsWith(cmp) pass",
                () => Assert.EndsWith("LO", "hello", StringComparison.OrdinalIgnoreCase),
                () => FwAssert.EndsWith("LO", "hello", StringComparison.OrdinalIgnoreCase),
                true
            ),
            (
                "Matches(string,string) pass",
                () => Assert.Matches("^h.*o$", "hello"),
                () => FwAssert.Matches("^h.*o$", "hello"),
                true
            ),
            (
                "Matches(string,string) fail",
                () => Assert.Matches("^x", "hello"),
                () => FwAssert.Matches("^x", "hello"),
                false
            ),
            (
                "Matches(Regex,string) pass",
                () => Assert.Matches(new Regex("l+"), "hello"),
                () => FwAssert.Matches(new Regex("l+"), "hello"),
                true
            ),
            (
                "DoesNotMatch pass",
                () => Assert.DoesNotMatch("^x", "hello"),
                () => FwAssert.DoesNotMatch("^x", "hello"),
                true
            ),
            (
                "DoesNotMatch fail",
                () => Assert.DoesNotMatch("ell", "hello"),
                () => FwAssert.DoesNotMatch("ell", "hello"),
                false
            ),
            (
                "IsType pass",
                () => Assert.IsType<string>("x"),
                () => FwAssert.IsType<string>("x"),
                true
            ),
            (
                "IsType fail derived",
                () => Assert.IsType<object>("x"),
                () => FwAssert.IsType<object>("x"),
                false
            ),
            (
                "IsType(object,bool) pass derived",
                () => Assert.IsType<object>("x", false),
                () => FwAssert.IsType<object>("x", false),
                true
            ),
            (
                "IsAssignableFrom pass",
                () => Assert.IsAssignableFrom<object>("x"),
                () => FwAssert.IsAssignableFrom<object>("x"),
                true
            ),
            (
                "IsAssignableFrom fail",
                () => Assert.IsAssignableFrom<int[]>("x"),
                () => FwAssert.IsAssignableFrom<int[]>("x"),
                false
            ),
            (
                "Throws<T>(Action) pass",
                () => Assert.Throws<InvalidOperationException>(throwsInvalid),
                () => FwAssert.Throws<InvalidOperationException>(throwsInvalid),
                true
            ),
            (
                "Throws<T>(Action) fail derived",
                () => Assert.Throws<ArgumentException>(throwsArgument),
                () => FwAssert.Throws<ArgumentException>(throwsArgument),
                false
            ),
            (
                "Throws<T>(Action) fail none",
                () => Assert.Throws<InvalidOperationException>(() => { }),
                () => FwAssert.Throws<InvalidOperationException>(() => { }),
                false
            ),
            (
                "Throws<T>(Func<object>) pass",
                () => Assert.Throws<InvalidOperationException>(funcThrows),
                () => FwAssert.Throws<InvalidOperationException>(funcThrows),
                true
            ),
            (
                "Throws(Type,Func<object>) pass",
                () => Assert.Throws(typeof(InvalidOperationException), funcThrows),
                () => FwAssert.Throws(typeof(InvalidOperationException), funcThrows),
                true
            ),
            (
                "ThrowsAny<T>(Action) pass derived",
                () => Assert.ThrowsAny<ArgumentException>(throwsArgument),
                () => FwAssert.ThrowsAny<ArgumentException>(throwsArgument),
                true
            ),
            (
                "ThrowsAny<T>(Action) fail",
                () => Assert.ThrowsAny<ArgumentException>(throwsInvalid),
                () => FwAssert.ThrowsAny<ArgumentException>(throwsInvalid),
                false
            ),
            (
                "ThrowsAny<T>(Func<object>) pass",
                () => Assert.ThrowsAny<Exception>(funcThrows),
                () => FwAssert.ThrowsAny<Exception>(funcThrows),
                true
            ),
            (
                "ThrowsAsync pass",
                () =>
                    Assert
                        .ThrowsAsync<InvalidOperationException>(asyncThrows)
                        .GetAwaiter()
                        .GetResult(),
                () =>
                    FwAssert
                        .ThrowsAsync<InvalidOperationException>(asyncThrows)
                        .GetAwaiter()
                        .GetResult(),
                true
            ),
            (
                "ThrowsAsync fail",
                () =>
                    Assert.ThrowsAsync<InvalidOperationException>(asyncOk).GetAwaiter().GetResult(),
                () =>
                    FwAssert
                        .ThrowsAsync<InvalidOperationException>(asyncOk)
                        .GetAwaiter()
                        .GetResult(),
                false
            ),
            (
                "ThrowsAnyAsync pass",
                () => Assert.ThrowsAnyAsync<Exception>(asyncThrows).GetAwaiter().GetResult(),
                () => FwAssert.ThrowsAnyAsync<Exception>(asyncThrows).GetAwaiter().GetResult(),
                true
            ),
            (
                "ThrowsAnyAsync fail",
                () => Assert.ThrowsAnyAsync<Exception>(asyncOk).GetAwaiter().GetResult(),
                () => FwAssert.ThrowsAnyAsync<Exception>(asyncOk).GetAwaiter().GetResult(),
                false
            ),
            ("Contains<T>(T,SortedSet) pass", () => Assert.Contains(2, sorted), () => FwAssert.Contains(2, sorted), true),
            ("DoesNotContain(IEnumerable,Predicate) pass", () => Assert.DoesNotContain(list, x => x == 9), () => FwAssert.DoesNotContain(list, x => x == 9), true),
            ("Matches(Regex,string) fail", () => Assert.Matches(new Regex("^z"), "hello"), () => FwAssert.Matches(new Regex("^z"), "hello"), false),
            ("Throws(Type,Func<object>) fail wrong type", () => Assert.Throws(typeof(ArgumentException), funcThrows), () => FwAssert.Throws(typeof(ArgumentException), funcThrows), false),
            ("Throws<T>(Func<object>) fail none", () => Assert.Throws<InvalidOperationException>(() => (object)1), () => FwAssert.Throws<InvalidOperationException>(() => (object)1), false),
            ("ThrowsAny<T>(Func<object>) fail none", () => Assert.ThrowsAny<Exception>(() => (object)1), () => FwAssert.ThrowsAny<Exception>(() => (object)1), false),
            ("IsType(object,bool) fail", () => Assert.IsType<string>(1, false), () => FwAssert.IsType<string>(1, false), false),
            ("Equal(float,float,float) fail", () => Assert.Equal(1.5f, 1.9f, 0.1f), () => FwAssert.Equal(1.5f, 1.9f, 0.1f), false),
            ("Equal(float,float,int) pass", () => Assert.Equal(1.501f, 1.502f, 2), () => FwAssert.Equal(1.501f, 1.502f, 2), true),
            ("False(bool,string) pass", () => Assert.False(false, "m"), () => FwAssert.False(false, "m"), true),
            ("False(bool,string) fail", () => Assert.False(true, "m"), () => FwAssert.False(true, "m"), false),
            ("True(bool,string) pass", () => Assert.True(true, "m"), () => FwAssert.True(true, "m"), true),
            ("True(bool?) pass", () => Assert.True((bool?)true), () => FwAssert.True((bool?)true), true),
            ("False(bool?) fail", () => Assert.False((bool?)true), () => FwAssert.False((bool?)true), false),
            ("NotInRange boundary fail", () => Assert.NotInRange(9, 1, 9), () => FwAssert.NotInRange(9, 1, 9), false),
            ("Equal(string) null vs empty fail", () => Assert.Equal("", (string?)null), () => FwAssert.Equal("", (string?)null), false),
            ("Equal(T[]) null both pass", () => Assert.Equal((int[]?)null, (int[]?)null), () => FwAssert.Equal((int[]?)null, (int[]?)null), true),
            ("Fail always fails", () => Assert.Fail("x"), () => FwAssert.Fail("x"), false),
        ];

        List<string> disagreements = [];
        foreach ((string name, Action x, Action f, bool expected) in table)
            Agree(disagreements, name, x, f, expected);
        Assert.True(disagreements.Count == 0, string.Join('\n', disagreements));
        Assert.True(table.Count(t => t.Item4) >= 40);
        Assert.True(table.Count(t => !t.Item4) >= 45);

        Exception? recordedX = Record.Exception(throwsInvalid);
        Exception? recordedF = Darkraise.Testing.Record.Exception(throwsInvalid);
        Assert.IsType<InvalidOperationException>(recordedX);
        Assert.IsType<InvalidOperationException>(recordedF);
        Assert.Null(Darkraise.Testing.Record.Exception(() => { }));
        Assert.IsType<InvalidOperationException>(
            Darkraise.Testing.Record.ExceptionAsync(asyncThrows).GetAwaiter().GetResult()
        );
        Assert.Null(Darkraise.Testing.Record.ExceptionAsync(asyncOk).GetAwaiter().GetResult());
    }
}

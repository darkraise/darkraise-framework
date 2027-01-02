using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Testing.Platform;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Census;
using Darkraise.Tests.Testing.Containment;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Darkraise.Tests.Testing.Platform;

public sealed partial class SessionFailureTests : IDisposable
{
    private const string Fixture = "Darkraise.Testing.Fixture.";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private readonly string dir = Directory.CreateTempSubdirectory("darkraise-session-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData("--journal", "--junit")]
    [InlineData("--journal", "--report-trx")]
    [InlineData("--junit", "--report-trx")]
    public void Reports_and_journal_must_use_distinct_files(string first, string second)
    {
        string file = F("shared.trx");
        File.WriteAllText(file, "original");
        string[] args =
            second == "--report-trx"
                ? [second, "--results-directory", dir, "--report-trx-filename", "shared.trx"]
                : [second, Path.Combine(dir, ".", "shared.trx")];
        FixtureResult result = PlatformFixture.Run(["--trait", "Kind=pass", first, file, .. args], Limit);
        Assert.Equal(5, result.ExitCode);
        Assert.Equal("original", File.ReadAllText(file));
    }

    [Fact]
    public void A_test_that_ignores_its_timeout_ends_the_process()
    {
        FixtureResult result = PlatformFixture.Run(
            ["--trait", "Kind=block-foreground", "--report-trx", "--report-trx-filename", "b.trx", "--results-directory", dir],
            Limit
        );

        Assert.Equal(10, result.ExitCode);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(31), $"took {result.Elapsed}");
        string text = result.Output + result.Error;
        Assert.Contains("the run ended early: ", text, StringComparison.Ordinal);
        Assert.Contains(Fixture + "Kind06BlockForeground.BlocksWithAForegroundThread", text, StringComparison.Ordinal);
        XDocument trx = XDocument.Load(F("b.trx"));
        XElement entry = Assert.Single(trx.Descendants(Trx + "UnitTestResult"));
        Assert.Equal("Failed", (string?)entry.Attribute("outcome"));
        Assert.Equal("1", (string?)trx.Descendants(Trx + "Counters").Single().Attribute("timeout"));
    }

    [Fact]
    public void An_unopenable_journal_is_a_session_failure()
    {
        string file = F("a-file");
        File.WriteAllText(file, "x");
        string path = Path.Combine(file, "darkraise.journal");

        FixtureResult result = PlatformFixture.Run(["--trait", "Kind=pass", "--journal", path], Limit);

        Assert.Equal(10, result.ExitCode);
        Assert.Contains($"cannot open the journal {path}: ", result.Output + result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_runner_fault_gives_every_open_case_an_error_state()
    {
        TestCase[] cases = [Case("a"), Case("b"), Case("c")];
        List<TestNode> published = [];
        NodePublisher publisher = new(node =>
        {
            lock (published)
                published.Add(node);
            return Task.CompletedTask;
        });
        RunSession session = new(
            (selected, options, _, _, _, _) =>
            {
                options.Observer!.OnStarted(selected[0]);
                throw new InvalidOperationException("boom");
            }
        );

        SessionOutcome outcome = await session.RunAsync(
            cases,
            new TestRunOptions(),
            publisher,
            TextWriter.Null,
            CancellationToken.None
        );

        Assert.Equal(new SessionOutcome(false, "the runner failed: boom", ForceExit: true), outcome);
        Assert.IsType<InProgressTestNodeStateProperty>(published[0].Properties.Single<TestNodeStateProperty>());
        Assert.Equal(["a", "b", "c"], published.Skip(1).Select(node => node.Uid.Value));
        Assert.All(
            published.Skip(1),
            node => Assert.IsType<ErrorTestNodeStateProperty>(node.Properties.Single<TestNodeStateProperty>())
        );
    }

    [Theory]
    [InlineData("cannot write /r/j.journal: denied", "cannot open the journal /r/j.journal: denied")]
    [InlineData("cannot write /r/u.xml: denied", "cannot write /r/u.xml: denied")]
    public async Task Only_the_journal_s_own_failure_names_the_journal(string writeFailure, string message)
    {
        RunSession session = new(
            (selected, _, _, _, _, _) =>
                Task.FromResult(
                    new TestRunSummary(0, 0, 0, selected.Count, [], EndedEarly: false, WriteFailed: true)
                    {
                        WriteFailure = writeFailure,
                    }
                )
        );

        SessionOutcome outcome = await session.RunAsync(
            [Case("a")],
            new TestRunOptions { JournalPath = "/r/j.journal" },
            new NodePublisher(_ => Task.CompletedTask),
            TextWriter.Null,
            CancellationToken.None
        );

        Assert.Equal(new SessionOutcome(false, message, ForceExit: false), outcome);
    }

    [Theory]
    [InlineData(null, "cannot publish a result: lost")]
    [InlineData("cannot write /r/u.xml: denied", "cannot write /r/u.xml: denied")]
    public async Task A_publish_that_throws_is_a_session_failure(string? writeFailure, string message)
    {
        RunSession session = new(
            (selected, options, _, _, _, _) =>
            {
                options.Observer!.OnStarted(selected[0]);
                return Task.FromResult(
                    new TestRunSummary(0, 0, 0, selected.Count, [], EndedEarly: false, WriteFailed: writeFailure is not null)
                    {
                        WriteFailure = writeFailure,
                    }
                );
            }
        );

        SessionOutcome outcome = await session.RunAsync(
            [Case("a")],
            new TestRunOptions(),
            new NodePublisher(_ => throw new IOException("lost")),
            TextWriter.Null,
            CancellationToken.None
        );

        Assert.Equal(new SessionOutcome(false, message, ForceExit: false), outcome);
    }

    [Fact]
    public void An_unwritable_junit_is_a_session_failure()
    {
        FixtureResult result = PlatformFixture.Run(["--trait", "Kind=pass", "--junit", dir], Limit);

        Assert.Equal(10, result.ExitCode);
        Assert.Contains($"cannot write {dir}: ", result.Output + result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelling_the_request_exits_3()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("SIGINT is sent with kill, which Windows does not have.");
        string journal = F("slow.journal");

        FixtureResult result = PlatformFixture.Run(
            ["--trait", "Kind=slow", "--journal", journal],
            Limit,
            process =>
            {
                Stopwatch waited = Stopwatch.StartNew();
                while (!Started(journal))
                {
                    Assert.True(waited.Elapsed < TimeSpan.FromSeconds(60), "the slow test never started");
                    Thread.Sleep(50);
                }
                using Process kill = Process.Start(
                    "kill",
                    ["-INT", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]
                );
                kill.WaitForExit();
            }
        );

        Assert.Equal(3, result.ExitCode);
    }

    [Fact]
    public void A_killed_run_rebuilds_its_report()
    {
        string journal = F("killed.journal");
        FixtureResult killed = PlatformFixture.Run(
            [
                "--trait",
                "Kind=failfast",
                "--trait",
                "Kind=after",
                "--workers",
                "1",
                "--report-trx",
                "--report-trx-filename",
                "x.trx",
                "--results-directory",
                dir,
                "--journal",
                journal,
            ],
            Limit
        );

        // Probe answer (c): when the test host dies, the platform's controller exits 7 and writes an empty TRX at the
        // requested path.
        Assert.Equal(7, killed.ExitCode);
        Assert.Equal("0", (string?)XDocument.Load(F("x.trx")).Descendants(Trx + "Counters").Single().Attribute("total"));
        Assert.DoesNotContain(
            File.ReadAllLines(journal),
            line => line.StartsWith("start\t" + Fixture + "Kind10After.", StringComparison.Ordinal)
        );

        FixtureResult rebuilt = PlatformFixture.Run(["--report-from", journal, "--results", F("x.trx")], Limit);
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string coreTests = Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            $"tests/Darkraise.Core.Tests/bin/{configuration}/net11.0/darkraise-core-tests.dll"
        );
        FixtureResult core = PlatformFixture.RunProcess(
            "dotnet",
            [coreTests, "--report-from", journal, "--results", F("core.trx")],
            Limit
        );

        Dictionary<string, string> expected = new()
        {
            [Fixture + "Kind07FailFast.FailsFast"] = "Failed",
            [Fixture + "Kind10After.First"] = "NotExecuted",
            [Fixture + "Kind10After.Second"] = "NotExecuted",
            [Fixture + "Kind10After.Third"] = "NotExecuted",
        };
        Assert.Equal(1, rebuilt.ExitCode);
        Assert.Equal(expected, Outcomes(F("x.trx")));
        Assert.Equal(1, core.ExitCode);
        Assert.Equal(expected, Outcomes(F("core.trx")));
    }

    [Fact]
    public void A_run_without_a_journal_writes_one_per_process()
    {
        string listed = F("listed");

        FixtureResult run = PlatformFixture.Run(["--trait", "Kind=pass", "--results-directory", F("run")], Limit);
        FixtureResult list = PlatformFixture.Run(["--list-tests", "--results-directory", listed], Limit);

        Assert.Equal(0, run.ExitCode);
        Assert.Single(Directory.GetFiles(F("run")), file => DefaultJournal().IsMatch(Path.GetFileName(file)));
        Assert.Equal(0, list.ExitCode);
        Assert.DoesNotContain(
            Directory.Exists(listed) ? Directory.GetFiles(listed) : [],
            file => Path.GetFileName(file).EndsWith(".journal", StringComparison.Ordinal)
        );
    }

    private string F(string name) => Path.Combine(dir, name);

    private static bool Started(string journal)
    {
        try
        {
            using FileStream stream = new(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream);
            return reader.ReadToEnd().Split('\n').Any(line => line.StartsWith("start\t", StringComparison.Ordinal));
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static Dictionary<string, string> Outcomes(string trx) =>
        XDocument
            .Load(trx)
            .Descendants(Trx + "UnitTestResult")
            .ToDictionary(result => (string)result.Attribute("testName")!, result => (string)result.Attribute("outcome")!);

    private static TestCase Case(string id) => new() { Id = id, Body = _ => ValueTask.CompletedTask };

    [GeneratedRegex(@"^darkraise-\d{15}-\d+\.journal$")]
    private static partial Regex DefaultJournal();
}

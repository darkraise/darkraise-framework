using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;

namespace Darkraise.Tests.Testing.Containment;

public sealed class ContainmentTests : IDisposable
{
    private const string Fixture = "Darkraise.Testing.Fixture.";
    private const string Slow = Fixture + "Kind08Slow.AwaitsItsTokenForAMinute";
    private const string FailFast = Fixture + "Kind07FailFast.FailsFast";

    private static readonly string[] Pass =
    [
        Fixture + "Kind01Pass.First",
        Fixture + "Kind01Pass.Second",
        Fixture + "Kind01Pass.Third",
    ];

    private static readonly string[] After =
    [
        Fixture + "Kind10After.First",
        Fixture + "Kind10After.Second",
        Fixture + "Kind10After.Third",
    ];

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("darkraise-fixture-");

    public void Dispose() => directory.Delete(recursive: true);

    [Theory]
    [InlineData("block", Fixture + "Kind05Block.BlocksForEver")]
    [InlineData("block-foreground", Fixture + "Kind06BlockForeground.BlocksWithAForegroundThread")]
    public void A_blocked_test_ends_the_run_with_code_4(string kind, string blocked)
    {
        // Timed from the blocked test's start, not the process start: a loaded machine can take seconds to start
        // the fixture, and the bound is about the timeout and the two grace periods (1 + 5 + 5 s).
        long blockedStarted = 0;
        FixtureResult result = FixtureProcess.Run(
            [
                "--workers",
                "1",
                "--trait",
                "Kind=" + kind,
                "--trait",
                "Kind=after",
                "--results",
                File("r.trx"),
                "--journal",
                File("r.journal"),
            ],
            Limit,
            (line, _) =>
            {
                if (line == "start " + blocked)
                    Interlocked.CompareExchange(ref blockedStarted, Stopwatch.GetTimestamp(), 0);
            }
        );
        TimeSpan afterStart = Stopwatch.GetElapsedTime(Interlocked.Read(ref blockedStarted));

        Assert.Equal(4, result.ExitCode);
        Assert.NotEqual(0, Interlocked.Read(ref blockedStarted));
        Assert.True(afterStart <= TimeSpan.FromSeconds(16), $"the run took {afterStart.TotalSeconds} s after {blocked} started");
        Dictionary<string, (string Outcome, string? Message)> trx = Trx(File("r.trx"));
        Assert.Equal(("Failed", "timed out after 1 s"), trx[blocked]);
        Assert.All(
            After,
            id =>
            {
                (string outcome, string? message) = trx[id];
                Assert.Equal("NotExecuted", outcome);
                Assert.NotNull(message);
                Assert.StartsWith("the run ended: ", message, StringComparison.Ordinal);
                Assert.Contains(blocked, message, StringComparison.Ordinal);
            }
        );
        Assert.Contains("start " + blocked, result.ErrorLines);
        Assert.DoesNotContain(
            result.ErrorLines,
            line => line.StartsWith("start " + Fixture + "Kind10After.", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_cooperative_timeout_fails_one_test_and_the_rest_run()
    {
        FixtureResult result = Run("--trait", "Kind=cancel", "--trait", "Kind=after", "--results", File("r.trx"));

        Assert.Equal(1, result.ExitCode);
        Dictionary<string, (string Outcome, string? Message)> trx = Trx(File("r.trx"));
        Assert.Equal(("Failed", "timed out after 1 s"), trx[Fixture + "Kind04Cancel.AwaitsItsToken"]);
        Assert.All(After, id => Assert.Equal("Passed", trx[id].Outcome));
    }

    [Fact]
    public void Fail_fast_leaves_a_journal_that_rebuilds()
    {
        FixtureResult result = Run(
            "--trait",
            "Kind=pass",
            "--trait",
            "Kind=failfast",
            "--trait",
            "Kind=after",
            "--results",
            File("r.trx"),
            "--journal",
            File("r.journal")
        );

        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEqual(4, result.ExitCode);
        if (OperatingSystem.IsWindows())
            Assert.Equal(42, result.ExitCode);
        Assert.False(System.IO.File.Exists(File("r.trx")));
        Assert.Equal("start " + FailFast, result.ErrorLines.Last(line => line.StartsWith("start ", StringComparison.Ordinal)));

        FixtureResult rebuilt = FixtureProcess.Run(["--report-from", File("r.journal"), "--results", File("rebuilt.trx")], Limit);

        Assert.Equal(1, rebuilt.ExitCode);
        Dictionary<string, (string Outcome, string? Message)> trx = Trx(File("rebuilt.trx"));
        Assert.All(Pass, id => Assert.Equal("Passed", trx[id].Outcome));
        Assert.Equal(("Failed", "the process ended while this test was running"), trx[FailFast]);
        Assert.All(After, id => Assert.Equal("NotExecuted", trx[id].Outcome));
    }

    [Fact]
    public void Sigterm_ends_the_run_with_code_4()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no SIGTERM to send.");
        int sent = 0;
        FixtureResult result = FixtureProcess.Run(
            ["--workers", "1", "--trait", "Kind=slow", "--trait", "Kind=after", "--results", File("r.trx")],
            Limit,
            (line, process) =>
            {
                if (line != "start " + Slow || Interlocked.Exchange(ref sent, 1) == 1)
                    return;
                using Process kill = Process.Start("kill", ["-TERM", process.Id.ToString(CultureInfo.InvariantCulture)])!;
                kill.WaitForExit();
            }
        );

        Assert.Equal(1, sent);
        Assert.Equal(4, result.ExitCode);
        Dictionary<string, (string Outcome, string? Message)> trx = Trx(File("r.trx"));
        Assert.All(After, id => Assert.Equal(("NotExecuted", "the run was cancelled"), trx[id]));
    }

    [Fact]
    public void Skips_exit_0_with_their_reasons()
    {
        FixtureResult result = Run("--trait", "Kind=pass", "--trait", "Kind=skip");

        Assert.Equal(0, result.ExitCode);
        string[] lines = result.Output.Split('\n');
        Assert.Equivalent(
            new[]
            {
                "skip " + Fixture + "Kind03Skip.ByAttribute: skipped by its attribute",
                "skip " + Fixture + "Kind03Skip.ByAssert: skipped by Assert.Skip",
            },
            lines.Where(line => line.StartsWith("skip ", StringComparison.Ordinal)).ToArray(),
            strict: true
        );
        Assert.Contains("result: 3 passed, 0 failed, 2 skipped", lines);
    }

    [Fact]
    public void The_list_is_stable_and_names_every_fixture_test()
    {
        FixtureResult first = Run("--list");
        FixtureResult second = Run("--list");

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(first.Output, second.Output);
        string[] expected =
        [
            .. Pass,
            Fixture + "Kind02Fail.Fails",
            Fixture + "Kind03Skip.ByAttribute",
            Fixture + "Kind03Skip.ByAssert",
            Fixture + "Kind04Cancel.AwaitsItsToken",
            Fixture + "Kind05Block.BlocksForEver",
            Fixture + "Kind06BlockForeground.BlocksWithAForegroundThread",
            FailFast,
            Slow,
            Fixture + "Kind09Readme.Adds_two_numbers",
            Fixture + "Kind09Readme.Counts_characters[0]",
            Fixture + "Kind09Readme.Counts_characters[1]",
            Fixture + "Kind09Readme.Adds[0]",
            Fixture + "Kind09Readme.Adds[1]",
            Fixture + "Kind09Readme.Parses_nested_tables",
            Fixture + "Kind09Readme.Reads_the_registry",
            Fixture + "Kind09ReadmeLifetime.Writes_to_its_output",
            .. After,
        ];
        Assert.Equal(string.Concat(expected.Select(id => id + "\n")), first.Output);
    }

    private static FixtureResult Run(params string[] args) => FixtureProcess.Run(["--workers", "1", .. args], Limit);

    private string File(string name) => Path.Combine(directory.FullName, name);

    private static Dictionary<string, (string Outcome, string? Message)> Trx(string path)
    {
        XDocument document = XDocument.Load(path);
        XNamespace ns = document.Root!.Name.Namespace;
        return document
            .Descendants(ns + "UnitTestResult")
            .ToDictionary(
                result => (string)result.Attribute("testName")!,
                result =>
                    (
                        (string)result.Attribute("outcome")!,
                        (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")
                    )
            );
    }
}

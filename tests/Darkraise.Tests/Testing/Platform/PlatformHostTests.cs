using System.Text.Json;
using System.Xml.Linq;
using Darkraise.Testing.Reporting;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Census;
using Darkraise.Tests.Testing.Containment;

namespace Darkraise.Tests.Testing.Platform;

public sealed class PlatformHostTests : IDisposable
{
    private const string Fixture = "Darkraise.Testing.Fixture.";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private readonly string dir = Directory.CreateTempSubdirectory("darkraise-platform-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void The_listing_is_the_registry_in_order()
    {
        FixtureResult framework = FixtureProcess.Run(["--list"], Limit);

        Assert.Equal(0, framework.ExitCode);
        Assert.Equal(Lines(framework.Output), Uids(List([])));
    }

    [Fact]
    public void Listed_nodes_carry_location_and_type()
    {
        JsonElement first = List([]).Single(test => test.GetProperty("uid").GetString() == Fixture + "Kind01Pass.First");

        string source = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests/Darkraise.Testing.Fixture/FixtureTests.cs");
        string[] lines = File.ReadAllLines(source);
        int classLine = Array.FindIndex(lines, line => line.Contains("class Kind01Pass", StringComparison.Ordinal));
        int firstLine = Array.FindIndex(lines, classLine, line => line.Contains(" First(", StringComparison.Ordinal)) + 1;
        JsonElement location = first.GetProperty("location");
        JsonElement type = first.GetProperty("type");
        Assert.Equal("FixtureTests.cs", Path.GetFileName(location.GetProperty("file").GetString()));
        Assert.Equal(firstLine, location.GetProperty("lineStart").GetInt32());
        Assert.Equal(
            Fixture + "Kind01Pass",
            type.GetProperty("namespace").GetString() + "." + type.GetProperty("typeName").GetString()
        );
    }

    [Fact]
    public void A_uid_filter_runs_one_test_and_a_tree_filter_one_class()
    {
        string byUid = Path.Combine(dir, "uid");
        FixtureResult uid = PlatformFixture.Run(
            ["--filter-uid", Fixture + "Kind01Pass.Second", "--report-trx", "--results-directory", byUid],
            Limit
        );
        FixtureResult tree = PlatformFixture.Run(
            [
                "--treenode-filter",
                "/*/Darkraise.Testing.Fixture/Kind10After/*",
                "--report-trx",
                "--report-trx-filename",
                "tree.trx",
                "--results-directory",
                dir,
            ],
            Limit
        );

        Assert.Equal(0, uid.ExitCode);
        Assert.Equal(
            new Dictionary<string, string> { [Fixture + "Kind01Pass.Second"] = "Passed" },
            Outcomes(Assert.Single(Directory.GetFiles(byUid, "*.trx")))
        );
        Assert.Equal(0, tree.ExitCode);
        Assert.Equal(
            ["First", "Second", "Third"],
            Outcomes(Path.Combine(dir, "tree.trx")).Select(result => result.Key[(Fixture + "Kind10After.").Length..]).Order()
        );
    }

    [Fact]
    public void The_reports_agree_with_the_framework_host()
    {
        string[] traits = ["--trait", "Kind=pass", "--trait", "Kind=fail", "--trait", "Kind=skip"];
        FixtureResult platform = PlatformFixture.Run(
            [
                .. traits,
                "--report-trx",
                "--report-trx-filename",
                "platform.trx",
                "--results-directory",
                dir,
                "--junit",
                F("platform.xml"),
                "--journal",
                F("platform.journal"),
            ],
            Limit
        );
        FixtureResult framework = FixtureProcess.Run(
            [.. traits, "--results", F("framework.trx"), "--junit", F("framework.xml")],
            Limit
        );

        Assert.Equal(2, platform.ExitCode);
        Assert.NotEqual(0, framework.ExitCode);
        Dictionary<string, string> expected = new()
        {
            [Fixture + "Kind01Pass.First"] = "Passed",
            [Fixture + "Kind01Pass.Second"] = "Passed",
            [Fixture + "Kind01Pass.Third"] = "Passed",
            [Fixture + "Kind02Fail.Fails"] = "Failed",
            [Fixture + "Kind03Skip.ByAttribute"] = "NotExecuted",
            [Fixture + "Kind03Skip.ByAssert"] = "NotExecuted",
        };
        Assert.Equal(expected, Outcomes(F("platform.trx")));
        Assert.Equal(expected, JUnit(F("platform.xml")));
        Assert.Equal(
            expected,
            JournalReader
                .Read(F("platform.journal"))
                .Results.ToDictionary(result => result.Case.Id, result => Normal(result.Outcome.ToString()))
        );
        Assert.Equal(expected, Outcomes(F("framework.trx")));
        Assert.Equal(expected, JUnit(F("framework.xml")));
    }

    [Fact]
    public void Too_few_tests_exit_9()
    {
        FixtureResult result = PlatformFixture.Run(
            ["--trait", "Kind=pass", "--minimum-expected-tests", "4", "--journal", F("pass.journal")],
            Limit
        );

        Assert.Equal(9, result.ExitCode);
        Assert.Equal(
            [TestOutcome.Passed, TestOutcome.Passed, TestOutcome.Passed],
            JournalReader.Read(F("pass.journal")).Results.Select(passed => passed.Outcome)
        );
    }

    [Fact]
    public void Both_hosts_select_the_same_shard()
    {
        List<string> covered = [];
        foreach (string shard in new[] { "1/3", "2/3", "3/3" })
        {
            // A shard can be empty: the framework host then exits 3 (no test selected) and the platform 8 (zero tests).
            FixtureResult framework = FixtureProcess.Run(["--list", "--shard", shard], Limit);
            Assert.Contains(framework.ExitCode, new[] { 0, 3 });
            string[] selected = framework.ExitCode == 0 ? Lines(framework.Output) : [];
            Assert.Equal(selected, Uids(List(["--shard", shard], selected.Length == 0 ? 8 : 0)));
            covered.AddRange(selected);
        }
        Assert.Equal(Uids(List([])).Order(), covered.Order());

        Assert.Equal(5, PlatformFixture.Run(["--list-tests", "json", "--shard", "0/3"], Limit).ExitCode);
    }

    [Fact]
    public void Filter_and_trait_options_select_as_the_framework_host_does()
    {
        string[] all = Uids(List([]));
        string text = all[0][..all[0].LastIndexOf('.')];
        foreach (
            string[] args in new[]
            {
                new[] { "--filter", text },
                ["--id", all[0], "--explicit", "--fail-fast"],
                ["--id", all[0], "--id", all[1], "--exclude", all[1]],
                ["--not-trait", "Kind=pass"],
                ["--trait", "Kind=pass", "--trait", "Kind=fail", "--not-trait", "Kind=fail"],
                ["--filter", text, "--filter", "Kind10After"],
            }
        )
        {
            FixtureResult framework = FixtureProcess.Run(["--list", .. args], Limit);
            Assert.Equal(0, framework.ExitCode);
            string[] expected = Lines(framework.Output);
            Assert.InRange(expected.Length, 1, all.Length - 1);
            Assert.Equal(expected, Uids(List(args)));
        }
    }

    [Fact]
    public void An_empty_selection_exits_8()
    {
        Assert.Equal(8, PlatformFixture.Run(["--filter", "no-such-test"], Limit).ExitCode);
    }

    [Fact]
    public void The_test_timeout_and_worker_options_reach_the_runner()
    {
        FixtureResult cancel = PlatformFixture.Run(
            [
                "--trait",
                "Kind=cancel",
                "--test-timeout",
                "3",
                "--workers",
                "1",
                "--report-trx",
                "--report-trx-filename",
                "t.trx",
                "--results-directory",
                dir,
            ],
            Limit
        );
        FixtureResult noLimit = PlatformFixture.Run(["--trait", "Kind=pass", "--test-timeout", "0"], Limit);
        FixtureResult after = PlatformFixture.Run(
            ["--trait", "Kind=after", "--workers", "1", "--journal", F("after.journal")],
            Limit
        );
        // Neither test declares the 2 s limit, and the two classes would overlap under more than one worker.
        FixtureResult serial = PlatformFixture.Run(
            [
                "--trait",
                "Kind=slow",
                "--trait",
                "Kind=cancel",
                "--test-timeout",
                "2",
                "--workers",
                "1",
                "--journal",
                F("serial.journal"),
            ],
            Limit
        );

        Assert.Equal(2, cancel.ExitCode);
        XElement awaits = Assert.Single(
            XDocument.Load(Path.Combine(dir, "t.trx")).Descendants(Trx + "UnitTestResult"),
            result => (string?)result.Attribute("testName") == Fixture + "Kind04Cancel.AwaitsItsToken"
        );
        Assert.Equal("Failed", (string?)awaits.Attribute("outcome"));
        Assert.Contains("timed out after 1 s", awaits.Descendants(Trx + "Message").Single().Value, StringComparison.Ordinal);
        Assert.Equal(0, noLimit.ExitCode);
        Assert.Equal(5, PlatformFixture.Run(["--test-timeout", "4294968"], Limit).ExitCode);
        Assert.Equal(5, PlatformFixture.Run(["--workers", "0"], Limit).ExitCode);
        Assert.Equal(0, after.ExitCode);
        Assert.Equal(2, serial.ExitCode);
        string[][] events =
        [
            .. File.ReadAllLines(F("serial.journal"))
                .Select(line => line.Split('\t'))
                .Where(fields => fields[0] is "start" or "end"),
        ];
        int running = 0;
        foreach (string[] fields in events)
        {
            running += fields[0] == "start" ? 1 : -1;
            Assert.InRange(running, 0, 1);
        }
        string[] slow = Assert.Single(
            events,
            fields => fields[0] == "end" && fields[1].EndsWith("AwaitsItsTokenForAMinute", StringComparison.Ordinal)
        );
        Assert.Contains("timed out after 2 s", slow[4], StringComparison.Ordinal);
        Assert.Equal(
            new[] { "First", "Second", "Third" }.Select(name => "start\t" + Fixture + "Kind10After." + name),
            File.ReadAllLines(F("after.journal")).Where(line => line.StartsWith("start\t", StringComparison.Ordinal))
        );
    }

    private string F(string name) => Path.Combine(dir, name);

    private static JsonElement[] List(string[] args, int exitCode = 0)
    {
        FixtureResult result = PlatformFixture.Run(["--list-tests", "json", .. args], Limit);
        Assert.True(result.ExitCode == exitCode, $"exit {result.ExitCode}: {result.Output}{result.Error}");
        using JsonDocument document = JsonDocument.Parse(result.Output);
        return [.. document.RootElement.GetProperty("tests").EnumerateArray().Select(test => test.Clone())];
    }

    private static string[] Uids(JsonElement[] tests) => [.. tests.Select(test => test.GetProperty("uid").GetString()!)];

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, string> Outcomes(string trx) =>
        XDocument
            .Load(trx)
            .Descendants(Trx + "UnitTestResult")
            .ToDictionary(
                result => (string)result.Attribute("testName")!,
                result => Normal((string)result.Attribute("outcome")!)
            );

    private static Dictionary<string, string> JUnit(string file) =>
        XDocument
            .Load(file)
            .Descendants("testcase")
            .ToDictionary(
                test => (string)test.Attribute("name")!,
                test =>
                    test.Element("failure") is not null ? "Failed"
                    : test.Element("skipped") is not null ? "NotExecuted"
                    : "Passed"
            );

    // A5's mapping: Timeout counts as Failed, and Skipped and NotRun as not executed.
    private static string Normal(string outcome) =>
        outcome switch
        {
            "Passed" => "Passed",
            "Failed" or "Timeout" => "Failed",
            nameof(TestOutcome.Skipped) or nameof(TestOutcome.NotRun) or "NotExecuted" => "NotExecuted",
            _ => outcome,
        };
}

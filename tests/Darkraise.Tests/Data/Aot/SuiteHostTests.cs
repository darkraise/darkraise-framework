using Darkraise.Data.AotTests;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Aot;

public sealed class SuiteHostTests : IDisposable
{
    private static readonly DatabaseServer P = new("postgres-18", "postgres", "18", "127.0.0.1", 1, "u", "p", "d");
    private static readonly DatabaseServer M = new("mysql-8.4", "mysql", "8.4", "127.0.0.1", 2, "u", "p", "d");
    private static readonly DatabaseServer S = new("sqlserver-2022", "sqlserver", "2022", "127.0.0.1", 3, "u", "p", "d");
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);

    private readonly StringWriter output = new() { NewLine = "\n" };
    private readonly StringWriter error = new() { NewLine = "\n" };
    private readonly List<string> ran = [];
    private DateTimeOffset now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        output.Dispose();
        error.Dispose();
    }

    [Fact]
    public async Task Usable_servers_run_every_test_in_file_order()
    {
        Assert.Equal(0, await RunAsync(new DatabaseAnnouncement(true, [P, M, S], []), [Recording("Works")]));
        Assert.Equal(
            [
                "darkraise-data-tests: tests 1, servers 3",
                "pass Announcement_is_usable 0.00 s",
                "pass Works(postgres-18) 1.50 s",
                "pass Works(mysql-8.4) 1.50 s",
                "pass Works(sqlserver-2022) 1.50 s",
                "result: 4 passed, 0 failed, 0 skipped",
            ],
            Lines(output)
        );
        Assert.Empty(error.ToString());
        Assert.Equal(["Works(postgres-18)", "Works(mysql-8.4)", "Works(sqlserver-2022)"], ran);

        Reset();
        Assert.Equal(
            0,
            await RunAsync(new DatabaseAnnouncement(true, [P, M, S], []), [Recording("Works"), Recording("Only_mysql", "mysql")])
        );
        string[] lines = Lines(output);
        Assert.Equal("darkraise-data-tests: tests 2, servers 3", lines[0]);
        Assert.Equal(
            [
                "Announcement_is_usable",
                "Works(postgres-18)",
                "Works(mysql-8.4)",
                "Only_mysql(mysql-8.4)",
                "Works(sqlserver-2022)",
            ],
            lines.Where(line => line.StartsWith("pass ", StringComparison.Ordinal)).Select(line => line.Split(' ')[1])
        );
        Assert.Equal("result: 5 passed, 0 failed, 0 skipped", lines[^1]);
    }

    [Fact]
    public async Task A_failed_row_prints_its_message_and_the_run_goes_on()
    {
        TaskCompletionSource never = new();
        BehaviourTest[] tests =
        [
            new("Fails_check", (_, _) => throw new BehaviourFailedException("expected 1\nbut was 2"), []),
            new("Throws_other", (_, _) => throw new InvalidOperationException("boom"), []),
            new("Never_ends", (_, _) => never.Task, []),
            Recording("Works", advance: false),
        ];

        Assert.Equal(1, await RunAsync(new DatabaseAnnouncement(true, [P], []), tests));
        Assert.Equal(
            [
                "darkraise-data-tests: tests 4, servers 1",
                "pass Announcement_is_usable 0.00 s",
                "FAIL Fails_check(postgres-18) 0.00 s",
                "  expected 1",
                "  but was 2",
                "FAIL Throws_other(postgres-18) 0.00 s",
                "  InvalidOperationException: boom",
                "FAIL Never_ends(postgres-18) 0.00 s",
                "  Never_ends on postgres-18 did not finish within 0.2 s",
                "pass Works(postgres-18) 0.00 s",
                "result: 2 passed, 3 failed, 0 skipped",
            ],
            Lines(output)
        );
    }

    [Fact]
    public async Task Announcement_problems_fail_and_usable_servers_still_run()
    {
        DatabaseAnnouncement partly = new(
            true,
            [P],
            [
                "DARKRAISE_DATA_REQUIRE names mysql-8.4, which /x/servers.json does not list",
                "/x/servers.json: lists sqlserver-2022 twice",
            ]
        );

        Assert.Equal(1, await RunAsync(partly, [Recording("Works", advance: false)]));
        Assert.Equal(
            [
                "darkraise-data-tests: tests 1, servers 1",
                "FAIL Announcement_is_usable 0.00 s",
                "  DARKRAISE_DATA_REQUIRE names mysql-8.4, which /x/servers.json does not list",
                "  /x/servers.json: lists sqlserver-2022 twice",
                "pass Works(postgres-18) 0.00 s",
                "result: 1 passed, 1 failed, 0 skipped",
            ],
            Lines(output)
        );

        Reset();
        Assert.Equal(
            1,
            await RunAsync(new DatabaseAnnouncement(true, [], ["/x/servers.json: lists no server"]), [Recording("Works")])
        );
        Assert.Equal(
            [
                "darkraise-data-tests: tests 1, servers 0",
                "FAIL Announcement_is_usable 0.00 s",
                "  /x/servers.json: lists no server",
                "FAIL Behaviour_suite 0.00 s",
                "  no usable database server: see Announcement_is_usable",
                "result: 0 passed, 2 failed, 0 skipped",
            ],
            Lines(output)
        );
        Assert.Empty(ran);
    }

    [Fact]
    public async Task Nothing_announced_skips_both_results()
    {
        Assert.Equal(0, await RunAsync(new DatabaseAnnouncement(false, [], []), [Recording("Works")]));
        Assert.Equal(
            [
                "darkraise-data-tests: tests 1, servers 0",
                "skip Announcement_is_usable no database server announced (DARKRAISE_DATA_SERVERS)",
                "skip Behaviour_suite no database server announced (DARKRAISE_DATA_SERVERS)",
                "result: 0 passed, 0 failed, 2 skipped",
            ],
            Lines(output)
        );
        Assert.Empty(ran);
    }

    [Fact]
    public async Task The_minimum_counts_the_results_that_ran()
    {
        DatabaseAnnouncement three = new(true, [P, M, S], []);

        Assert.Equal(1, await RunAsync(three, [Recording("Works")], "--minimum-expected-tests", "5"));
        Assert.Equal(["result: 4 passed, 0 failed, 0 skipped", "ran 4 tests, expected at least 5"], Lines(output)[^2..]);

        Reset();
        Assert.Equal(0, await RunAsync(three, [Recording("Works")], "--minimum-expected-tests", "4"));
        Assert.Equal("result: 4 passed, 0 failed, 0 skipped", Lines(output)[^1]);

        Reset();
        Assert.Equal(
            1,
            await RunAsync(new DatabaseAnnouncement(false, [], []), [Recording("Works")], "--minimum-expected-tests", "1")
        );
        Assert.Equal("ran 0 tests, expected at least 1", Lines(output)[^1]);

        Reset();
        BehaviourTest fails = new("Fails", (_, _) => throw new BehaviourFailedException("x"), []);
        Assert.Equal(1, await RunAsync(new DatabaseAnnouncement(true, [P], []), [fails], "--minimum-expected-tests", "2"));
        Assert.DoesNotContain(Lines(output), line => line.StartsWith("ran ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_usage_error_runs_nothing()
    {
        foreach (string[] arguments in SuiteArgumentsTests.Refused)
        {
            Reset();
            Assert.Equal(2, await RunAsync(new DatabaseAnnouncement(true, [P], []), [Recording("Works")], arguments));
            Assert.Empty(output.ToString());
            Assert.Equal(["usage: darkraise-data-tests [--results FILE] [--minimum-expected-tests N]"], Lines(error));
            Assert.Empty(ran);
        }
    }

    private Task<int> RunAsync(
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        params string[] arguments
    ) => SuiteHost.RunAsync(arguments, announcement, tests, Limit, output, error, () => now);

    private BehaviourTest Recording(string name, params string[] providers) => Recording(name, advance: true, providers);

    private BehaviourTest Recording(string name, bool advance, params string[] providers) =>
        new(
            name,
            (server, _) =>
            {
                ran.Add($"{name}({server.Id})");
                if (advance)
                    now += TimeSpan.FromSeconds(1.5);
                return Task.CompletedTask;
            },
            providers
        );

    private void Reset()
    {
        output.GetStringBuilder().Clear();
        error.GetStringBuilder().Clear();
        ran.Clear();
    }

    private static string[] Lines(StringWriter writer)
    {
        string[] parts = writer.ToString().Split('\n');
        return parts[^1].Length == 0 ? parts[..^1] : parts;
    }
}

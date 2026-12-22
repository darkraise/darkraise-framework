using System.Diagnostics;
using System.Reflection;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class BehaviourRowsTests
{
    private static readonly DatabaseServer S1 = new("postgres-18", "postgres", "18", "127.0.0.1", 1, "u", "p", "d");
    private static readonly DatabaseServer S2 = new("mysql-8.4", "mysql", "8.4", "127.0.0.1", 2, "u", "p", "d");
    private static readonly BehaviourTest T1 = new("Works", (_, _) => Task.CompletedTask, []);
    private static readonly BehaviourTest T2 = new("Only_mysql", (_, _) => Task.CompletedTask, ["mysql"]);
    private static readonly BehaviourTest LocalA = new("a", (_, _) => Task.CompletedTask, []);
    private static readonly BehaviourTest LocalB = new("b", (_, _) => Task.CompletedTask, []);

    [Fact]
    public void Rows_follow_the_announcement()
    {
        BehaviourTest[] tests = [T1, T2];

        Assert.Equal(
            [new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null)],
            BehaviourRows.For(new DatabaseAnnouncement(false, [], []), tests)
        );
        Assert.Equal(
            [new BehaviourRow("-", "-", null, "no usable database server: see Announcement_is_usable")],
            BehaviourRows.For(new DatabaseAnnouncement(true, [], ["/x/servers.json: lists no server"]), tests)
        );
        Assert.Equal(
            [
                new BehaviourRow("postgres-18", "Works", null, null),
                new BehaviourRow("mysql-8.4", "Works", null, null),
                new BehaviourRow("mysql-8.4", "Only_mysql", null, null),
            ],
            BehaviourRows.For(new DatabaseAnnouncement(true, [S1, S2], []), tests)
        );
    }

    [Fact]
    public void Filter_keeps_named_tests()
    {
        IReadOnlyList<BehaviourTest> all = BehaviourSuite.All;
        DatabaseAnnouncement postgres = new(true, [S1], []);

        Assert.Equal(
            ["Every_kind_through_unnest_and_any", "Verification_modes"],
            BehaviourRows
                .For(postgres, all, " Every_kind_through_unnest , Verification_modes")
                .Select(row => row.Test)
                .Order(StringComparer.Ordinal)
        );
        string[] every = [.. all.Where(test => test.AppliesTo(S1)).Select(test => test.Name)];
        Assert.Equal(every, BehaviourRows.For(postgres, all, null).Select(row => row.Test));
        Assert.Equal(every, BehaviourRows.For(postgres, all, "").Select(row => row.Test));
        Assert.Equal(
            [new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null)],
            BehaviourRows.For(new DatabaseAnnouncement(false, [], []), all, "Verification_modes")
        );
        Assert.Equal(
            [new BehaviourRow("-", "-", null, "DARKRAISE_DATA_TESTS matches no behaviour test")],
            BehaviourRows.For(postgres, all, "No_such_test")
        );
        Assert.Equal(
            [new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null)],
            BehaviourRows.For(new DatabaseAnnouncement(false, [], []), all, "No_such_test")
        );
        BehaviourTest mysqlOnly = new("Only_mysql", (_, _) => Task.CompletedTask, ["mysql"]);
        Assert.Equal(
            [new BehaviourRow("-", "-", null, "DARKRAISE_DATA_TESTS matches no behaviour test an announced server runs")],
            BehaviourRows.For(postgres, [mysqlOnly], "Only_mysql")
        );
    }

    [Fact]
    public void Local_checks_run_whatever_the_announcement()
    {
        BehaviourTest t = new("t", (_, _) => Task.CompletedTask, ["postgres"]);
        DatabaseServer postgres = new("postgres-14", "postgres", "14", "127.0.0.1", 1, "u", "p", "d");

        Assert.Equal(
            [
                new BehaviourRow("local", "a", null, null),
                new BehaviourRow("local", "b", null, null),
                new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null),
            ],
            BehaviourRows.For(new DatabaseAnnouncement(false, [], []), [t], [LocalA, LocalB], null)
        );
        Assert.Equal(
            [
                new BehaviourRow("local", "a", null, null),
                new BehaviourRow("local", "b", null, null),
                new BehaviourRow("postgres-14", "t", null, null),
            ],
            BehaviourRows.For(new DatabaseAnnouncement(true, [postgres], []), [t], [LocalA, LocalB], null)
        );
    }

    [Fact]
    public void A_local_check_of_one_provider_runs_beside_its_servers_or_with_none()
    {
        BehaviourTest local = new("needs postgres", (_, _) => Task.CompletedTask, ["postgres"]);
        BehaviourTest t = new("t", (_, _) => Task.CompletedTask, []);
        BehaviourRow row = new("local", "needs postgres", null, null);

        Assert.Contains(row, BehaviourRows.For(new DatabaseAnnouncement(false, [], []), [t], [local], null));
        Assert.Contains(row, BehaviourRows.For(new DatabaseAnnouncement(true, [S2, S1], []), [t], [local], null));
        Assert.Equal(
            [new BehaviourRow("mysql-8.4", "t", null, null)],
            BehaviourRows.For(new DatabaseAnnouncement(true, [S2], []), [t], [local], null)
        );
        Assert.Contains(
            "an announced server runs",
            Assert.Single(BehaviourRows.For(new DatabaseAnnouncement(true, [S2], []), [t], [local], "needs")).Fail,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Filter_reaches_local_checks()
    {
        BehaviourTest t = new("t", (_, _) => Task.CompletedTask, ["postgres"]);
        DatabaseAnnouncement unset = new(false, [], []);
        DatabaseAnnouncement postgres = new(true, [new("postgres-14", "postgres", "14", "127.0.0.1", 1, "u", "p", "d")], []);

        Assert.Equal(
            [
                new BehaviourRow("local", "b", null, null),
                new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null),
            ],
            BehaviourRows.For(unset, [t], [LocalA, LocalB], "b")
        );
        Assert.Equal([new BehaviourRow("local", "b", null, null)], BehaviourRows.For(postgres, [t], [LocalA, LocalB], "b"));
        Assert.Equal(
            [new BehaviourRow("-", "-", null, "DARKRAISE_DATA_TESTS matches no behaviour test")],
            BehaviourRows.For(postgres, [t], [LocalA, LocalB], "zzz")
        );
        Assert.Equal(
            [new BehaviourRow("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null)],
            BehaviourRows.For(unset, [t], [LocalA, LocalB], "zzz")
        );
    }

    [Fact]
    public void Resolve_gives_the_local_server()
    {
        DatabaseAnnouncement announcement = new(true, [S1], []);

        (BehaviourTest test, DatabaseServer server) = BehaviourRows.Resolve(
            new BehaviourRow("local", "a", null, null),
            announcement,
            [T1],
            [LocalA, LocalB]
        );

        Assert.Same(LocalA, test);
        Assert.Same(DatabaseServers.Local, server);
        Assert.Equal(("local", "local", 0), (server.Id, server.Provider, server.Port));
        Assert.Equal(("", "", "", ""), (server.Host, server.User, server.Password, server.Database));
        Assert.Equal(
            (T1, S1),
            BehaviourRows.Resolve(new BehaviourRow("postgres-18", "Works", null, null), announcement, [T1], [LocalA])
        );
    }

    [Fact]
    public async Task A_test_past_its_limit_fails_and_does_not_hang()
    {
        TimeSpan limit = TimeSpan.FromMilliseconds(200);
        TaskCompletionSource never = new();
        Stopwatch elapsed = Stopwatch.StartNew();

        BehaviourFailedException late = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            BehaviourRunner.RunAsync(T1 with { Run = (_, _) => never.Task }, S1, limit, CancellationToken.None)
        );

        Assert.Equal("Works on postgres-18 did not finish within 0.2 s", late.Message);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(20), elapsed.Elapsed.ToString());

        BehaviourFailedException own = new("x");
        Assert.Same(
            own,
            await Assert.ThrowsAsync<BehaviourFailedException>(() =>
                BehaviourRunner.RunAsync(T1 with { Run = (_, _) => throw own }, S1, limit, CancellationToken.None)
            )
        );

        DatabaseServer? ran = null;
        await BehaviourRunner.RunAsync(
            T1 with
            {
                Run = (server, _) =>
                {
                    ran = server;
                    return Task.CompletedTask;
                },
            },
            S1,
            limit,
            CancellationToken.None
        );
        Assert.Same(S1, ran);
    }

    [Fact]
    public async Task A_test_that_blocks_its_thread_fails_at_the_limit()
    {
        ManualResetEventSlim release = new();
        Stopwatch elapsed = Stopwatch.StartNew();
        try
        {
            BehaviourFailedException late = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
                BehaviourRunner.RunAsync(
                    T1 with
                    {
                        Run = (_, _) =>
                        {
                            release.Wait(CancellationToken.None);
                            return Task.CompletedTask;
                        },
                    },
                    S1,
                    TimeSpan.FromMilliseconds(200),
                    CancellationToken.None
                )
            );

            Assert.Equal("Works on postgres-18 did not finish within 0.2 s", late.Message);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(20), elapsed.Elapsed.ToString());
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void Both_hosts_share_one_limit()
    {
        const BindingFlags declared =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        Assert.Equal(TimeSpan.FromSeconds(60), BehaviourRunner.DefaultLimit);
        Assert.DoesNotContain(typeof(BehaviourSuiteTests).GetFields(declared), field => field.FieldType == typeof(TimeSpan));
        Assert.DoesNotContain(
            typeof(BehaviourSuiteTests).GetProperties(declared),
            property => property.PropertyType == typeof(TimeSpan)
        );
    }

    [Fact]
    public async Task A_test_past_its_limit_is_told_to_stop()
    {
        CancellationToken seen = default;

        BehaviourFailedException late = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            BehaviourRunner.RunAsync(
                T1 with
                {
                    Run = (_, token) =>
                    {
                        seen = token;
                        return Task.Delay(Timeout.Infinite, token);
                    },
                },
                S1,
                TimeSpan.FromMilliseconds(200),
                CancellationToken.None
            )
        );

        Assert.Equal("Works on postgres-18 did not finish within 0.2 s", late.Message);
        Assert.True(seen.IsCancellationRequested);
    }
}

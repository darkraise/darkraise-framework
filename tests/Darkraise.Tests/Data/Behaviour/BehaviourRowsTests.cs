using System.Diagnostics;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class BehaviourRowsTests
{
    private static readonly DatabaseServer S1 = new("postgres-18", "postgres", "18", "127.0.0.1", 1, "u", "p", "d");
    private static readonly DatabaseServer S2 = new("mysql-8.4", "mysql", "8.4", "127.0.0.1", 2, "u", "p", "d");
    private static readonly BehaviourTest T1 = new("Works", (_, _) => Task.CompletedTask, []);
    private static readonly BehaviourTest T2 = new("Only_mysql", (_, _) => Task.CompletedTask, ["mysql"]);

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
    public async Task A_test_past_its_limit_fails_and_does_not_hang()
    {
        TimeSpan limit = TimeSpan.FromMilliseconds(200);
        TaskCompletionSource never = new();
        Stopwatch elapsed = Stopwatch.StartNew();

        BehaviourFailedException late = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            BehaviourRunner.RunAsync(T1 with { Run = (_, _) => never.Task }, S1, limit, CancellationToken.None)
        );

        Assert.Equal("Works on postgres-18 did not finish within 0.2 s", late.Message);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(3), elapsed.Elapsed.ToString());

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

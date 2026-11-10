using System.Collections.Concurrent;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CoarseTeamTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(1000)]
    [InlineData(100003)]
    public void For_VisitsEveryIndexExactlyOnce(int count)
    {
        using var team = new CoarseTeam(3);
        var visits = new int[count];

        CoarseTeam.For(
            team,
            count,
            (from, to) =>
            {
                for (int i = from; i < to; i++)
                    Interlocked.Increment(ref visits[i]);
            }
        );

        Assert.All(visits, v => Assert.Equal(1, v));
    }

    [Fact]
    public void For_WithNoTeam_RunsOneRangeOnTheCallingThread()
    {
        var ranges = new List<(int From, int To, int Thread)>();

        CoarseTeam.For(null, 50, (from, to) => ranges.Add((from, to, Environment.CurrentManagedThreadId)));

        Assert.Equal([(0, 50, Environment.CurrentManagedThreadId)], ranges);
    }

    [Fact]
    public void For_OverZeroItems_RunsNothing()
    {
        using var team = new CoarseTeam(2);
        bool ran = false;

        CoarseTeam.For(team, 0, (_, _) => ran = true);
        CoarseTeam.For(null, 0, (_, _) => ran = true);

        Assert.False(ran);
    }

    [Fact]
    public void For_CanBeCalledAgainAfterEveryJob()
    {
        using var team = new CoarseTeam(3);
        for (int job = 0; job < 200; job++)
        {
            long sum = 0;
            CoarseTeam.For(
                team,
                500,
                (from, to) => Interlocked.Add(ref sum, Enumerable.Range(from, to - from).Sum(i => (long)i))
            );
            Assert.Equal(500L * 499 / 2, sum);
        }
    }

    [Fact]
    public void For_RethrowsAFailureFromTheBodyOnTheCaller()
    {
        using var team = new CoarseTeam(3);

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            CoarseTeam.For(team, 400, (from, _) => throw new InvalidOperationException($"range {from}"))
        );

        Assert.StartsWith("range ", thrown.Message);
        bool ran = false;
        CoarseTeam.For(team, 10, (_, _) => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public void For_UsesMoreThanTheCallingThread()
    {
        using var team = new CoarseTeam(3);
        var threads = new ConcurrentDictionary<int, bool>();

        CoarseTeam.For(
            team,
            64,
            (_, _) =>
            {
                threads[Environment.CurrentManagedThreadId] = true;
                Thread.Sleep(5);
            }
        );

        Assert.True(threads.Count > 1);
    }

    [Fact]
    public void For_RethrowsAFailureThatHappensOnlyOnAHelperThread()
    {
        using var team = new CoarseTeam(3);
        int caller = Environment.CurrentManagedThreadId;
        using var helperEntered = new ManualResetEventSlim();

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            CoarseTeam.For(
                team,
                400,
                (_, _) =>
                {
                    if (Environment.CurrentManagedThreadId != caller)
                    {
                        helperEntered.Set();
                        throw new InvalidOperationException("helper");
                    }
                    // The caller holds its chunk until a helper has claimed one, so the helper path is always taken.
                    Assert.True(helperEntered.Wait(TimeSpan.FromSeconds(30)));
                }
            )
        );

        Assert.Equal("helper", thrown.Message);
    }

    [Fact]
    public void Dispose_StopsTheHelpersAndMayRepeat()
    {
        var team = new CoarseTeam(2);
        Assert.Equal(2, team.LiveHelpersForTests);

        team.Dispose();
        team.Dispose();

        Assert.Equal(0, team.LiveHelpersForTests);
    }
}

namespace Darkraise.Tests;

public sealed class ManualClockTests
{
    [Fact]
    public void A_deferring_clock_runs_due_callbacks_only_when_asked()
    {
        var clock = new ManualClock { DefersCallbacks = true };
        var fired = new List<(string Timer, TimeSpan At)>();
        using var first = clock.CreateTimer(
            _ => fired.Add(("1 s", clock.Elapsed)),
            null,
            TimeSpan.FromSeconds(1),
            Timeout.InfiniteTimeSpan
        );
        var second = clock.CreateTimer(
            _ => fired.Add(("2 s", clock.Elapsed)),
            null,
            TimeSpan.FromSeconds(2),
            Timeout.InfiniteTimeSpan
        );

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(fired);
        second.Dispose();
        clock.RunDeferred();

        Assert.Equal(new (string, TimeSpan)[] { ("1 s", TimeSpan.FromSeconds(3)), ("2 s", TimeSpan.FromSeconds(3)) }, fired);
        clock.RunDeferred();
        Assert.Equal(2, fired.Count);
    }

    [Fact]
    public void Advance_fires_due_timers_in_order_at_their_own_due_time()
    {
        var clock = new ManualClock();
        var fired = new List<(string Timer, TimeSpan At)>();
        ITimer? rearming = null;
        var rearmed = false;
        using var late = clock.CreateTimer(
            _ => fired.Add(("30 ms", clock.Elapsed)),
            null,
            TimeSpan.FromMilliseconds(30),
            Timeout.InfiniteTimeSpan
        );
        rearming = clock.CreateTimer(
            _ =>
            {
                fired.Add((rearmed ? "re-armed" : "10 ms", clock.Elapsed));
                if (rearmed)
                    return;
                rearmed = true;
                rearming!.Change(TimeSpan.FromMilliseconds(15), Timeout.InfiniteTimeSpan);
            },
            null,
            TimeSpan.FromMilliseconds(10),
            Timeout.InfiniteTimeSpan
        );

        clock.Advance(TimeSpan.FromMilliseconds(40));

        Assert.Equal(
            new (string, TimeSpan)[]
            {
                ("10 ms", TimeSpan.FromMilliseconds(10)),
                ("re-armed", TimeSpan.FromMilliseconds(25)),
                ("30 ms", TimeSpan.FromMilliseconds(30)),
            },
            fired
        );
        Assert.Equal(TimeSpan.FromMilliseconds(40), clock.Elapsed);
        Assert.Equal(new DateTimeOffset(2026, 10, 16, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(40), clock.GetUtcNow());
        rearming.Dispose();
    }
}

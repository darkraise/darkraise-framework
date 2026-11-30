namespace Darkraise.Tests;

public sealed class ManualClockTests
{
    [Fact]
    public void The_test_assembly_has_one_manual_time_provider()
    {
        // The testing framework's own tests check the runner's clock readings one by one, with clocks that step on each
        // reading; those are named here, so any other copy of ManualClock still fails.
        string[] steppingClocks =
        [
            "Darkraise.Tests.Testing.Running.ConsoleLineTests+QuarterClock",
            "Darkraise.Tests.Testing.Running.ConsoleLineTests+CountingClock",
            "Darkraise.Tests.Testing.Reporting.JournalTests+QuarterClock",
        ];
        var providers = typeof(ManualClockTests)
            .Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(TimeProvider)))
            .Where(t => !steppingClocks.Contains(t.FullName));

        Assert.Equal(new[] { typeof(ManualClock) }, providers);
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

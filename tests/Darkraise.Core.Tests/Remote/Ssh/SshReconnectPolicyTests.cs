using Darkraise.Remote;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Ssh;

// The numbers a reconnecting connection goes by, the waits that come of them, and what an event of it says.
public sealed class SshReconnectPolicyTests
{
    // The most that a timer takes.
    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(4_294_967_294);

    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);

    [Fact]
    public void A_policy_begins_with_its_defaults()
    {
        var policy = new SshReconnectPolicy();

        Assert.Equal(TimeSpan.FromSeconds(1), policy.FirstDelay);
        Assert.Equal(TimeSpan.FromSeconds(60), policy.LongestDelay);
        Assert.Null(policy.MaxAttempts);
    }

    [Fact]
    public void A_value_at_its_bound_is_taken_and_one_beyond_it_is_named()
    {
        var least = new SshReconnectPolicy
        {
            FirstDelay = OneTick,
            LongestDelay = OneTick,
            MaxAttempts = 1,
        };
        Assert.Equal(OneTick, least.FirstDelay);
        Assert.Equal(OneTick, least.LongestDelay);
        Assert.Equal(1, least.MaxAttempts);
        SshReconnectPolicy most = least with { FirstDelay = LongestTime, LongestDelay = LongestTime, MaxAttempts = null };
        Assert.Equal(LongestTime, most.FirstDelay);
        Assert.Equal(LongestTime, most.LongestDelay);
        Assert.Null(most.MaxAttempts);

        (string Name, Func<SshReconnectPolicy> Make)[] refused =
        [
            ("FirstDelay", () => new SshReconnectPolicy { FirstDelay = TimeSpan.Zero }),
            ("FirstDelay", () => new SshReconnectPolicy { FirstDelay = Timeout.InfiniteTimeSpan }),
            ("FirstDelay", () => new SshReconnectPolicy { FirstDelay = LongestTime + OneTick }),
            ("LongestDelay", () => new SshReconnectPolicy { LongestDelay = TimeSpan.Zero }),
            ("LongestDelay", () => new SshReconnectPolicy { LongestDelay = Timeout.InfiniteTimeSpan }),
            ("LongestDelay", () => new SshReconnectPolicy { LongestDelay = LongestTime + OneTick }),
            ("MaxAttempts", () => new SshReconnectPolicy { MaxAttempts = 0 }),
            ("MaxAttempts", () => new SshReconnectPolicy { MaxAttempts = -1 }),
        ];
        foreach ((string name, Func<SshReconnectPolicy> make) in refused)
        {
            Assert.Equal(name, Assert.Throws<ArgumentOutOfRangeException>(make).ParamName);
        }
    }

    // FirstDelay times two for each attempt before this one, but no more than LongestDelay, times a random factor from 0.5 to 1.
    // The rows are milliseconds; the last ones are where the doubling leaves what an int, a long and a double hold.
    [Theory]
    [InlineData(1_000L, 60_000L, 1, 1_000L)]
    [InlineData(1_000L, 60_000L, 2, 2_000L)]
    [InlineData(1_000L, 60_000L, 6, 32_000L)]
    [InlineData(1_000L, 60_000L, 7, 60_000L)]
    [InlineData(5_000L, 2_000L, 1, 2_000L)]
    [InlineData(1L, 4_294_967_294L, 32, 2_147_483_648L)]
    [InlineData(1L, 4_294_967_294L, 33, 4_294_967_294L)]
    [InlineData(1_000L, 60_000L, 65, 60_000L)]
    [InlineData(1_000L, 60_000L, 2_000, 60_000L)]
    [InlineData(1_000L, 60_000L, int.MaxValue, 60_000L)]
    public void The_waits_double_up_to_the_longest_and_a_random_half_is_taken_off(
        long first,
        long longest,
        int attempt,
        long expected
    )
    {
        var policy = new SshReconnectPolicy
        {
            FirstDelay = TimeSpan.FromMilliseconds(first),
            LongestDelay = TimeSpan.FromMilliseconds(longest),
        };
        double shortest = double.MaxValue;
        double farthest = 0;
        for (int i = 0; i < 2_000; i++)
        {
            double part = policy.DelayOf(attempt).TotalMilliseconds / expected;
            shortest = Math.Min(shortest, part);
            farthest = Math.Max(farthest, part);
        }

        Assert.InRange(shortest, 0.5, 0.55);
        Assert.InRange(farthest, 0.95, 1);
    }

    // A timer counts whole milliseconds, and one of none would be no wait at all.
    [Fact]
    public void A_wait_is_a_whole_number_of_milliseconds_and_never_nothing()
    {
        var policy = new SshReconnectPolicy { FirstDelay = OneTick };
        Assert.Equal(TimeSpan.FromMilliseconds(1), policy.DelayOf(1));

        policy = new SshReconnectPolicy { FirstDelay = TimeSpan.FromMilliseconds(7.3) };
        for (int i = 0; i < 100; i++)
        {
            TimeSpan delay = policy.DelayOf(1);
            Assert.Equal(0, delay.Ticks % TimeSpan.TicksPerMillisecond);
            Assert.InRange(delay, TimeSpan.FromMilliseconds(4), TimeSpan.FromMilliseconds(8));
        }
    }

    // An application makes the arguments itself when it tests its own handler.
    [Fact]
    public void The_arguments_of_an_event_hold_what_they_are_given()
    {
        var failure = new RemoteConnectionException("The host is away.", isTransient: true);
        var change = new SshReconnectEventArgs(SshReconnectState.Waiting, 3, TimeSpan.FromSeconds(4), failure);
        Assert.Equal(SshReconnectState.Waiting, change.State);
        Assert.Equal(3, change.Attempt);
        Assert.Equal(TimeSpan.FromSeconds(4), change.Delay);
        Assert.Same(failure, change.Failure);

        change = new SshReconnectEventArgs(SshReconnectState.Stopped, 0, TimeSpan.Zero, null);
        Assert.Equal(SshReconnectState.Stopped, change.State);
        Assert.Equal(0, change.Attempt);
        Assert.Equal(TimeSpan.Zero, change.Delay);
        Assert.Null(change.Failure);

        (string Name, Func<SshReconnectEventArgs> Make)[] refused =
        [
            ("state", () => new SshReconnectEventArgs((SshReconnectState)4, 0, TimeSpan.Zero, null)),
            ("state", () => new SshReconnectEventArgs((SshReconnectState)(-1), 0, TimeSpan.Zero, null)),
            ("attempt", () => new SshReconnectEventArgs(SshReconnectState.Waiting, -1, TimeSpan.Zero, null)),
            ("delay", () => new SshReconnectEventArgs(SshReconnectState.Waiting, 1, -OneTick, null)),
        ];
        foreach ((string name, Func<SshReconnectEventArgs> make) in refused)
        {
            Assert.Equal(name, Assert.Throws<ArgumentOutOfRangeException>(make).ParamName);
        }
    }
}

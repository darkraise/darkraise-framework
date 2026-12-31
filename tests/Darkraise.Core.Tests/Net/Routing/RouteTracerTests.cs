using System.Net.NetworkInformation;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Routing;

public sealed class RouteTracerTests
{
    private const int Interval = 1000;

    [Fact]
    public async Task A_trace_that_is_not_continuous_ends_when_the_destination_has_answered()
    {
        var route = ScriptedRoute.OfLength(3);
        using var tracer = route.CreateTracer(maxHops: 4, continuous: false);

        await tracer.StartAsync();
        await route.StartHopsAsync(3);
        // The destination has answered: the hops before it wait no longer, and the last hop still has its one probe.
        await route.StepWhenArmedAsync(1);
        await ScriptedRoute.UntilAsync(() => !tracer.IsRunning);
        await route.ArmedAsync(0);
        route.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal([1, 2, 3, 4], route.Sent);
        Assert.Equal([1, 2, 3, 4], tracer.Hops.Select(hop => hop.Ttl));
        Assert.Equal([false, false, true, false], tracer.Hops.Select(hop => hop.IsDestination));
        Assert.All(tracer.Hops, hop => Assert.Equal((1, 1), (hop.PacketsSent, hop.PacketsReceived)));
    }

    [Theory]
    [InlineData("answer")]
    [InlineData("timeout")]
    [InlineData("not sent")]
    public async Task A_trace_that_is_not_continuous_waits_for_every_hop_before_the_destination(string outcome)
    {
        var second = Pending();
        var route = new ScriptedRoute((ttl, _) => ttl == 2 ? second.Task : Task.FromResult(ScriptedRoute.Answer(ttl, 3)));
        using var tracer = route.CreateTracer(maxHops: 3, continuous: false);

        await tracer.StartAsync();
        await route.StepWhenArmedAsync(2);
        await route.StepWhenArmedAsync(2);
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [_, _, { IsDestination: true }]);
        await route.ArmedAsync(0);

        Assert.True(tracer.IsRunning);

        if (outcome == "not sent")
            second.SetException(new PingException("The network is down."));
        else
            second.SetResult(outcome == "answer" ? ScriptedRoute.FromRouter(2) : ScriptedRoute.Lost);
        await ScriptedRoute.UntilAsync(() => !tracer.IsRunning);

        Assert.Equal([1, 2, 3], route.Sent);
        Assert.Equal((1, outcome == "answer" ? 1 : 0), (tracer.Hops[1].PacketsSent, tracer.Hops[1].PacketsReceived));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_an_answer_of_the_destination_each_hop_is_probed_at_every_interval_until_the_stop(bool continuous)
    {
        const int Rounds = 4;
        var route = new ScriptedRoute((ttl, _) => Task.FromResult(ttl == 1 ? ScriptedRoute.FromRouter(1) : ScriptedRoute.Lost));
        using var tracer = route.CreateTracer(maxHops: 2, continuous: continuous);

        await tracer.StartAsync();
        await route.StartHopsAsync(2);
        for (var round = 0; round < Rounds; round++)
            await route.AdvanceWhenArmedAsync(2, Interval);
        await route.ArmedAsync(2);

        Assert.True(tracer.IsRunning);

        await ScriptedRoute.Limited(tracer.StopAsync());

        Assert.False(tracer.IsRunning);
        for (var ttl = 1; ttl <= 2; ttl++)
        {
            var times = route.Probes.Where(probe => probe.Ttl == ttl).Select(probe => probe.At.TotalMilliseconds).ToArray();
            Assert.Equal(Rounds + 1, times.Length);
            Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= Interval, $"TTL {ttl}: {pair}"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_probe_that_cannot_be_sent_counts_as_lost_and_the_hop_goes_on(bool refusedByThePlatform)
    {
        Exception failure = refusedByThePlatform
            ? new PlatformNotSupportedException("No ping here.")
            : new PingException("The network is down.");
        var route = new ScriptedRoute(
            (_, earlier) => earlier == 1 ? throw failure : Task.FromResult(ScriptedRoute.FromRouter(1))
        );
        using var tracer = route.CreateTracer(maxHops: 1, history: true);

        await tracer.StartAsync();
        await route.AdvanceWhenArmedAsync(1, Interval);
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);

        Assert.Equal((2, 1, IPStatus.Unknown), (hop.PacketsSent, hop.PacketsReceived, hop.LastStatus));
        Assert.Equal(2, hop.Stats.Count);

        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(1);

        Assert.Equal((3, 2, IPStatus.TtlExpired), (hop.PacketsSent, hop.PacketsReceived, hop.LastStatus));
        Assert.True(tracer.IsRunning);
    }

    [Fact]
    public async Task The_destination_is_the_lowest_hop_that_it_answered()
    {
        var second = Pending();
        var route = new ScriptedRoute(
            (ttl, earlier) => ttl == 2 && earlier == 0 ? second.Task : Task.FromResult(ScriptedRoute.Answer(ttl, 2))
        );
        using var tracer = route.CreateTracer(maxHops: 3);

        await tracer.StartAsync();
        await route.StepWhenArmedAsync(2);
        await route.StepWhenArmedAsync(2);
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [_, _, { IsDestination: true }]);
        await route.ArmedAsync(2);
        second.SetResult(ScriptedRoute.Reached);
        await route.ArmedAsync(3);

        Assert.Equal([false, true, false], tracer.Hops.Select(hop => hop.IsDestination));

        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(2);

        Assert.Equal([1, 1, 2, 2, 3], route.Sent.Order());
        Assert.Equal([1, 2, 3], tracer.Hops.Select(hop => hop.Ttl));
        Assert.Equal([false, true, false], tracer.Hops.Select(hop => hop.IsDestination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastStatus_is_that_of_the_last_probe(bool history)
    {
        var route = new ScriptedRoute(
            (_, earlier) => Task.FromResult(earlier == 1 ? ScriptedRoute.FromRouter(1) : ScriptedRoute.Lost)
        );
        using var tracer = route.CreateTracer(maxHops: 1, history: history);

        await tracer.StartAsync();
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);

        Assert.Equal((IPStatus.TimedOut, "Request timed out"), (hop.LastStatus, hop.GetDisplayName()));

        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(1);

        Assert.Equal(IPStatus.TtlExpired, hop.LastStatus);

        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(1);

        Assert.Equal(IPStatus.TimedOut, hop.LastStatus);
        Assert.Equal(history ? 3 : 0, hop.Stats.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastUpdatedAt_moves_with_every_probe(bool answered)
    {
        var route = new ScriptedRoute((_, _) => Task.FromResult(answered ? ScriptedRoute.FromRouter(1) : ScriptedRoute.Lost));
        using var tracer = route.CreateTracer(maxHops: 1);
        var started = route.Clock.GetUtcNow();

        await tracer.StartAsync();
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);

        Assert.Equal(started.LocalDateTime, hop.LastUpdatedAt);

        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(1);

        Assert.Equal(started.AddMilliseconds(Interval).LocalDateTime, hop.LastUpdatedAt);
    }

    // Where the system pings through its own program, .NET names a router's answer TimeExceeded.
    [Theory]
    [InlineData(IPStatus.TtlExpired)]
    [InlineData(IPStatus.TimeExceeded)]
    public async Task The_answer_of_a_router_is_timed_by_the_tracer(IPStatus status)
    {
        var pending = Pending();
        var route = new ScriptedRoute((_, _) => pending.Task);
        using var tracer = route.CreateTracer(maxHops: 1, history: true);

        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => route.Sent.Length == 1);
        route.Clock.Advance(TimeSpan.FromMilliseconds(7));
        pending.SetResult(ScriptedRoute.FromRouter(1) with { Status = status });
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);

        Assert.True(hop.IsReachable);
        Assert.False(hop.IsDestination);
        Assert.Equal(ScriptedRoute.Router(1), hop.Address);
        Assert.Equal((1, 1), (hop.PacketsSent, hop.PacketsReceived));
        Assert.Equal((7L, 7L, 7L), (hop.LastRtt, hop.BestRtt, hop.WorstRtt));
        Assert.Equal(7, Assert.Single(hop.Stats).RoundtripTime);
    }

    [Fact]
    public async Task The_answer_of_the_destination_has_the_time_that_the_system_measured()
    {
        var pending = Pending();
        var route = new ScriptedRoute((_, _) => pending.Task);
        using var tracer = route.CreateTracer(maxHops: 1);

        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => route.Sent.Length == 1);
        route.Clock.Advance(TimeSpan.FromMilliseconds(50));
        pending.SetResult(ScriptedRoute.Reached);
        await route.ArmedAsync(1);

        Assert.Equal(ScriptedRoute.Reached.RoundtripTime, Assert.Single(tracer.Hops).LastRtt);
    }

    [Fact]
    public async Task A_name_is_looked_up_also_when_the_first_probe_had_no_answer()
    {
        var route = new ScriptedRoute(
            (_, earlier) => Task.FromResult(earlier == 0 ? ScriptedRoute.Lost : ScriptedRoute.FromRouter(1))
        );
        using var tracer = route.CreateTracer(maxHops: 1);

        await tracer.StartAsync();
        await route.AdvanceWhenArmedAsync(1, Interval);
        var hop = Assert.Single(tracer.Hops);
        await ScriptedRoute.UntilAsync(() => hop.HostName is not null);

        Assert.Equal(ScriptedRoute.NameOf(ScriptedRoute.Router(1)), hop.HostName);
    }

    [Fact]
    public async Task A_changed_address_clears_the_old_name_at_once_and_gets_its_own()
    {
        var name = new TaskCompletionSource<string>();
        var route = new ScriptedRoute((_, earlier) => Task.FromResult(ScriptedRoute.FromRouter(earlier + 1)))
        {
            Lookup = ScriptedRoute.Names(
                (address, _) => address.Equals(ScriptedRoute.Router(1)) ? Task.FromResult("first") : name.Task
            ),
        };
        using var tracer = route.CreateTracer(maxHops: 1);

        await tracer.StartAsync();
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);
        await ScriptedRoute.UntilAsync(() => hop.HostName == "first");
        route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        await route.ArmedAsync(1);

        Assert.Equal(ScriptedRoute.Router(2), hop.Address);
        Assert.Null(hop.HostName);

        name.SetResult("second");
        await ScriptedRoute.UntilAsync(() => hop.HostName is not null);

        Assert.Equal("second", hop.HostName);
    }

    [Fact]
    public async Task The_name_of_an_address_that_the_hop_no_longer_has_is_not_kept()
    {
        var late = new TaskCompletionSource<string>();
        var route = new ScriptedRoute((_, earlier) => Task.FromResult(ScriptedRoute.FromRouter(earlier + 1)))
        {
            Lookup = ScriptedRoute.Names(
                (address, _) => address.Equals(ScriptedRoute.Router(1)) ? late.Task : Task.FromResult("second")
            ),
        };
        using var tracer = route.CreateTracer(maxHops: 1);

        await tracer.StartAsync();
        await route.AdvanceWhenArmedAsync(1, Interval);
        await route.ArmedAsync(1);
        var hop = Assert.Single(tracer.Hops);
        await ScriptedRoute.UntilAsync(() => hop.HostName is not null);
        // The lookup goes on inside this call, because its source runs its continuations there.
        late.SetResult("first");

        Assert.Equal((ScriptedRoute.Router(2), "second"), (hop.Address, hop.HostName));
    }

    [Fact]
    public async Task An_address_that_has_no_name_is_its_own_and_is_looked_up_once()
    {
        var asked = 0;
        var route = new ScriptedRoute((_, earlier) => Task.FromResult(ScriptedRoute.FromRouter(1 + (earlier % 2))))
        {
            Lookup = ScriptedRoute.Names(
                (_, _) =>
                {
                    Interlocked.Increment(ref asked);
                    throw new InvalidOperationException("No name.");
                }
            ),
        };
        using var tracer = route.CreateTracer(maxHops: 1);

        await tracer.StartAsync();
        for (var probe = 0; probe < 5; probe++)
        {
            await route.ArmedAsync(1);
            var hop = Assert.Single(tracer.Hops);
            var expected = ScriptedRoute.Router(1 + (probe % 2)).ToString();
            await ScriptedRoute.UntilAsync(() => hop.HostName == expected);
            route.Clock.Advance(TimeSpan.FromMilliseconds(Interval));
        }

        Assert.Equal(2, asked);
    }

    private static TaskCompletionSource<PingProbe> Pending() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

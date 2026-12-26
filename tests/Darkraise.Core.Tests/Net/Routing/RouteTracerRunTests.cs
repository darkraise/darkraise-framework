using System.Net;
using System.Net.Sockets;
using Darkraise.Net;
using Darkraise.Net.Routing;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Routing;

public sealed class RouteTracerRunTests
{
    [Fact]
    public async Task A_second_start_is_refused_while_the_first_resolves_the_destination()
    {
        var addresses = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = Resolving((_, _) => addresses.Task);
        using var tracer = route.CreateTracer(maxHops: 1, destination: "host.test");

        var first = tracer.StartAsync();
        var second = tracer.StartAsync();
        addresses.SetResult([ScriptedRoute.Destination]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ScriptedRoute.Limited(second));
        await ScriptedRoute.Limited(first);
        await route.ArmedAsync(1);
        Assert.Equal([1], route.Sent);
        Assert.Equal(ScriptedRoute.Destination, tracer.Destination);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tracer.StartAsync());
    }

    [Fact]
    public async Task A_tracer_disposed_while_it_resolves_the_destination_starts_nothing()
    {
        var addresses = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = Resolving((_, _) => addresses.Task);
        var tracer = route.CreateTracer(maxHops: 1, destination: "host.test");

        var starting = tracer.StartAsync();
        tracer.Dispose();
        addresses.SetResult([ScriptedRoute.Destination]);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => ScriptedRoute.Limited(starting));
        Assert.False(tracer.IsRunning);
        Assert.Empty(tracer.Hops);
        Assert.Empty(route.Sent);
    }

    [Fact]
    public async Task A_start_that_finds_no_address_does_not_keep_the_next_one_out()
    {
        var known = false;
        var route = Resolving(
            (_, _) =>
                known
                    ? Task.FromResult(new[] { ScriptedRoute.Destination })
                    : throw new SocketException((int)SocketError.HostNotFound)
        );
        using var tracer = route.CreateTracer(maxHops: 1, destination: "host.test");

        await Assert.ThrowsAsync<ArgumentException>(() => tracer.StartAsync());
        Assert.False(tracer.IsRunning);

        known = true;
        await tracer.StartAsync();

        Assert.True(tracer.IsRunning);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tracer_starts_again_and_forgets_the_run_before(bool stopped)
    {
        var length = 1;
        var route = new ScriptedRoute((ttl, _) => Task.FromResult(ScriptedRoute.Answer(ttl, Volatile.Read(ref length))));
        using var tracer = route.CreateTracer(maxHops: 2, continuous: stopped);

        await tracer.StartAsync();
        await route.StepWhenArmedAsync(stopped ? 2 : 1);
        await ScriptedRoute.UntilAsync(() => route.Sent.Length == 2);
        if (stopped)
            await ScriptedRoute.Limited(tracer.StopAsync());
        await ScriptedRoute.UntilAsync(() => !tracer.IsRunning);
        await route.ArmedAsync(0);
        var before = tracer.Hops;

        Assert.Equal([true, false], before.Select(hop => hop.IsDestination));

        Volatile.Write(ref length, 2);
        await tracer.StartAsync();

        Assert.Equal([1], tracer.Hops.Select(hop => hop.Ttl));

        await route.StepWhenArmedAsync(2);
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [_, { IsDestination: true }]);

        Assert.False(tracer.Hops[0].IsDestination);
        Assert.Equal(1, tracer.Hops[0].PacketsSent);
        Assert.NotSame(before[0], tracer.Hops[0]);
    }

    [Fact]
    public async Task An_answer_to_the_run_before_says_nothing_about_this_one()
    {
        var late = new TaskCompletionSource<PingProbe>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new ScriptedRoute(
            (ttl, earlier) => ttl == 1 && earlier == 0 ? late.Task : Task.FromResult(ScriptedRoute.Answer(ttl, 2))
        );
        using var tracer = route.CreateTracer(maxHops: 2);

        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => route.Sent.Length == 1);
        await route.ArmedAsync(1);
        var before = Assert.Single(tracer.Hops);
        // The second hop has not begun, so the stop does not wait for the first one's probe.
        await ScriptedRoute.Limited(tracer.StopAsync());
        await route.ArmedAsync(0);
        await tracer.StartAsync();
        await route.ArmedAsync(2);
        late.SetResult(ScriptedRoute.Reached);
        await ScriptedRoute.UntilAsync(() => before.IsDestination);
        route.Clock.Advance(TimeSpan.FromMilliseconds(30));
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [_, { PacketsReceived: 1 }]);
        await route.ArmedAsync(2);

        Assert.Equal([false, true], tracer.Hops.Select(hop => hop.IsDestination));
    }

    [Fact]
    public async Task The_probes_go_without_a_payload_once_the_system_has_refused_it()
    {
        var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<int?>();
        using var tracer = new RouteTracer(
            new RouteTracingOptions
            {
                Destination = "192.0.2.9",
                MaxHops = 1,
                ProbeIntervalMs = 1,
                BufferSize = 5,
            },
            (_, _, data, token) =>
            {
                sent.Add(data?.Length);
                if (data is not null)
                    throw new PlatformNotSupportedException("No payload of yours.");
                if (sent.Count < 3)
                    return Task.FromResult(ScriptedRoute.Lost);
                third.TrySetResult();
                return Task.Delay(Timeout.Infinite, token).ContinueWith(_ => ScriptedRoute.Lost, TaskScheduler.Default);
            }
        );

        await tracer.StartAsync();
        await ScriptedRoute.Limited(third.Task);

        Assert.Equal([5, null, null], sent);
        Assert.Equal(1, Assert.Single(tracer.Hops).PacketsSent);
    }

    private static ScriptedRoute Resolving(Func<string, CancellationToken, Task<IPAddress[]>> addresses) =>
        new((ttl, _) => Task.FromResult(ScriptedRoute.Answer(ttl, 2)))
        {
            Lookup = new DnsLookup(addresses, (address, _) => Task.FromResult(ScriptedRoute.NameOf(address))),
        };
}

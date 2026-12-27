using System.Net;
using System.Net.Sockets;
using Darkraise.Net;
using Darkraise.Net.Routing;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Routing;

public sealed class RouteTracerRunTests
{
    [Fact]
    public async Task A_trace_that_is_not_continuous_ends_with_the_names_of_its_hops()
    {
        var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = Naming((_, _) => name.Task);
        using var tracer = route.CreateTracer(maxHops: 1, continuous: false);

        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [{ IsDestination: true }] && route.Clock.Armed == 0);
        await Task.Delay(50); // Time to end too early.
        Assert.True(tracer.IsRunning);
        name.SetResult("host.test");
        await ScriptedRoute.UntilAsync(() => !tracer.IsRunning);

        Assert.Equal("host.test", Assert.Single(tracer.Hops).HostName);
    }

    [Fact]
    public async Task A_stop_does_not_wait_for_a_name()
    {
        var route = Naming((_, _) => new TaskCompletionSource<string>().Task);
        using var tracer = route.CreateTracer(maxHops: 1, continuous: false);

        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [{ IsDestination: true }] && route.Clock.Armed == 0);

        await ScriptedRoute.Limited(tracer.StopAsync());
        Assert.False(tracer.IsRunning);
    }

    [Fact]
    public async Task A_trace_that_ends_during_a_report_is_reported_once_more()
    {
        var name = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = Naming((_, _) => name.Task);
        using var tracer = route.CreateTracer(maxHops: 1, continuous: false);
        var reported = new List<string?>();
        await tracer.StartAsync();
        await ScriptedRoute.UntilAsync(() => tracer.Hops is [{ IsDestination: true }] && route.Clock.Armed == 0);

        var polling = tracer.PollResultsAsync(
            100,
            new Reports(hops =>
            {
                reported.Add(Assert.Single(hops).HostName);
                name.TrySetResult("host.test");
                Assert.True(SpinWait.SpinUntil(() => !tracer.IsRunning, TimeSpan.FromSeconds(10)));
            }),
            CancellationToken.None
        );
        await route.AdvanceWhenArmedAsync(1, 100);
        await ScriptedRoute.UntilAsync(() => polling.IsCompleted || route.Clock.Armed == 1);
        route.Clock.Advance(TimeSpan.FromMilliseconds(100));
        await ScriptedRoute.Limited(polling);

        Assert.Equal(2, reported.Count);
        Assert.NotEqual("host.test", reported[0]);
        Assert.Equal("host.test", reported[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_trace_that_is_ended_during_a_report_is_not_reported_again(bool disposed)
    {
        var route = ScriptedRoute.OfLength(1);
        using var tracer = route.CreateTracer(maxHops: 1);
        var reports = 0;
        await tracer.StartAsync();
        await route.ArmedAsync(1);

        var polling = tracer.PollResultsAsync(
            100,
            new Reports(hops =>
            {
                reports++;
                if (disposed)
                    tracer.Dispose();
                else
                    _ = tracer.StopAsync();
                Assert.True(SpinWait.SpinUntil(() => !tracer.IsRunning, TimeSpan.FromSeconds(10)));
            }),
            CancellationToken.None
        );
        await route.AdvanceWhenArmedAsync(2, 100);
        await ScriptedRoute.UntilAsync(() => polling.IsCompleted || route.Clock.Armed == 1);
        route.Clock.Advance(TimeSpan.FromMilliseconds(100));
        await ScriptedRoute.Limited(polling);

        Assert.Equal(1, reports);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_running_trace_ends_with_its_tracer_and_with_the_token_of_its_start(bool disposed)
    {
        var route = ScriptedRoute.OfLength(1);
        using var caller = new CancellationTokenSource();
        using var tracer = route.CreateTracer(maxHops: 1);
        await tracer.StartAsync(caller.Token);
        await route.ArmedAsync(1);

        if (disposed)
            tracer.Dispose();
        else
            await caller.CancelAsync();

        await ScriptedRoute.UntilAsync(() => !tracer.IsRunning && route.Clock.Armed == 0);
        Assert.Equal([1], route.Sent);
    }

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

    // The destination answers the first hop, and the test says what its name is.
    private static ScriptedRoute Naming(Func<IPAddress, CancellationToken, Task<string>> name) =>
        new((ttl, _) => Task.FromResult(ScriptedRoute.Answer(ttl, 1))) { Lookup = ScriptedRoute.Names(name) };

    private static ScriptedRoute Resolving(Func<string, CancellationToken, Task<IPAddress[]>> addresses) =>
        new((ttl, _) => Task.FromResult(ScriptedRoute.Answer(ttl, 2)))
        {
            Lookup = new DnsLookup(addresses, (address, _) => Task.FromResult(ScriptedRoute.NameOf(address))),
        };

    // Reports on the thread that polls, as a caller's own IProgress may.
    private sealed class Reports(Action<IReadOnlyList<HopInfo>> report) : IProgress<IReadOnlyList<HopInfo>>
    {
        public void Report(IReadOnlyList<HopInfo> value) => report(value);
    }
}

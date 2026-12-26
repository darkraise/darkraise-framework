using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using Darkraise.Net;
using Darkraise.Net.Routing;
using Darkraise.Net.Watching;

namespace Darkraise.Tests.Net.Routing;

// The route between a tracer and its destination. No probe leaves the process: the test says what each one gets, from its TTL
// and the number of probes that this TTL has had before. The clock moves only when the test moves it.
internal sealed class ScriptedRoute(Func<int, int, Task<PingProbe>> answer)
{
    public static readonly IPAddress Destination = new(new byte[] { 192, 0, 2, 9 });
    public static readonly PingProbe Reached = new(IPStatus.Success, Destination, 9);
    public static readonly PingProbe Lost = new(IPStatus.TimedOut, null, 0);

    // A hop that probes without a pause is cut off here, by an exception that ends it, so that its test fails and does not hang.
    private const int MostProbesOfAHop = 50;

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    // Between the first probes of two hops.
    private static readonly TimeSpan StartStep = TimeSpan.FromMilliseconds(30);

    private readonly ConcurrentQueue<(int Ttl, TimeSpan At)> _probes = new();

    public ManualClock Clock { get; } = new();

    public DnsLookup Lookup { get; init; } = Names((address, _) => Task.FromResult(NameOf(address)));

    public (int Ttl, TimeSpan At)[] Probes => [.. _probes];

    public int[] Sent => [.. _probes.Select(probe => probe.Ttl)];

    // The destination stands behind length - 1 routers, and every probe is answered at once.
    public static ScriptedRoute OfLength(int length) => new((ttl, _) => Task.FromResult(Answer(ttl, length)));

    public static PingProbe Answer(int ttl, int length) => ttl < length ? FromRouter(ttl) : Reached;

    // .NET gives the answer of a router no time.
    public static PingProbe FromRouter(int number) => new(IPStatus.TtlExpired, Router(number), 0);

    public static IPAddress Router(int number) => new(new byte[] { 198, 51, 100, (byte)number });

    public static string NameOf(IPAddress address) => "name of " + address;

    public static DnsLookup Names(Func<IPAddress, CancellationToken, Task<string>> name) =>
        new((_, _) => Task.FromResult(new[] { Destination }), name);

    public RouteTracer CreateTracer(
        int maxHops,
        bool continuous = true,
        bool history = false,
        string destination = "192.0.2.9"
    ) =>
        new(
            new RouteTracingOptions
            {
                Destination = destination,
                ContinuousMode = continuous,
                MaxHops = maxHops,
                LogPingHistory = history,
            },
            SendAsync,
            Lookup,
            Clock
        );

    // Moves the clock through the start of the first hops, as long as each of them waits for its interval: that is one timer, and
    // the wait before the next hop is another.
    public async Task StartHopsAsync(int hops)
    {
        for (var running = 1; running < hops; running++)
            await StepWhenArmedAsync(running + 1);
    }

    public async Task StepWhenArmedAsync(int timers)
    {
        await ArmedAsync(timers);
        Clock.Advance(StartStep);
    }

    // Moves the clock when so many timers wait for it, so that no probe is overtaken.
    public async Task AdvanceWhenArmedAsync(int timers, int milliseconds)
    {
        await ArmedAsync(timers);
        Clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
    }

    public Task ArmedAsync(int timers) => UntilAsync(() => Clock.Armed == timers);

    public static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + (long)Guard.TotalMilliseconds;
        for (var turn = 0; !condition(); turn++)
        {
            Assert.True(Environment.TickCount64 < deadline, "The condition did not hold within ten seconds.");
            if (turn < 200)
                await Task.Yield();
            else
                await Task.Delay(1);
        }
    }

    public static Task Limited(Task task) => task.WaitAsync(Guard);

    private async Task<PingProbe> SendAsync(IPAddress destination, int ttl, CancellationToken token)
    {
        var earlier = _probes.Count(probe => probe.Ttl == ttl);
        _probes.Enqueue((ttl, Clock.Elapsed));
        // No answer comes back inside the call, as from the system, and none on the caller's context.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        if (earlier >= MostProbesOfAHop)
            throw new InvalidOperationException("The hop probes without end.");
        if (!destination.Equals(Destination))
            throw new InvalidOperationException("The probe is for another destination.");
        return await answer(ttl, earlier).ConfigureAwait(false);
    }
}

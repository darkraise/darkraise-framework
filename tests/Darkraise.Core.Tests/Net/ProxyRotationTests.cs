using System.Collections.Concurrent;
using Darkraise.Net;
using Darkraise.Net.Models;
using Darkraise.Net.ProxyProviders;
using Darkraise.Tests.Net.Routing;

namespace Darkraise.Tests.Net;

// Which provider is asked, which proxy is pinged, and how a call ends. No provider asks a site and no ping goes out.
public sealed class ProxyRotationTests
{
    private const int MaxPing = 250;

    [Fact]
    public async Task A_call_that_finds_no_proxy_pings_each_one_once_and_fails()
    {
        var a = new ScriptedProvider("a", Answer("a1", "a2"));
        var b = new ScriptedProvider("b", Fail());
        var c = new ScriptedProvider("c", Answer("c1"));
        var pinger = new ScriptedPinger();
        using var service = new ProxyService(pinger, null, [a, b, c]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => NextAsync(service));

        Assert.Equal("a1 a2 c1", pinger.Asked);
        // Their second answers held nothing new; b failed and is out until a reset.
        Assert.Equal("a:2 b:1 c:2", Calls(a, b, c));
    }

    [Fact]
    public async Task A_provider_that_never_gives_the_same_proxy_twice_is_asked_ten_times()
    {
        var a = new ScriptedProvider("a", call => Task.FromResult(Proxies(["a" + call])));
        var pinger = new ScriptedPinger();
        using var service = new ProxyService(pinger, null, [a]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => NextAsync(service));

        Assert.Equal("a:10", Calls(a));
        Assert.Equal("a1 a2 a3 a4 a5 a6 a7 a8 a9 a10", pinger.Asked);
    }

    [Fact]
    public async Task A_provider_of_one_proxy_for_each_request_is_asked_on_after_a_dead_one()
    {
        var a = new ScriptedProvider("a", call => Task.FromResult(Proxies(["a" + call])));
        using var service = new ProxyService(new ScriptedPinger("a3"), null, [a]);

        Assert.Equal("a3", await NextAsync(service));
        Assert.Equal("a:3", Calls(a));
    }

    [Fact]
    public async Task What_one_call_has_tried_the_next_one_tries_again()
    {
        var a = new ScriptedProvider("a", Answer("a1"));
        var pinger = new ScriptedPinger();
        using var service = new ProxyService(pinger, null, [a]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => NextAsync(service));

        pinger.Answers("a1");

        Assert.Equal("a1", await NextAsync(service));
    }

    [Theory]
    [InlineData("at once")]
    [InlineData("later")]
    [InlineData("by a timeout of its own")]
    public async Task A_provider_that_throws_is_passed_over_and_asked_again_by_the_next_call(string how)
    {
        var a = new ScriptedProvider("a", _ => Throw(how), Answer("a1"));
        var b = new ScriptedProvider("b", Answer("b1"));
        using var service = new ProxyService(new ScriptedPinger("a1", "b1"), null, [a, b]);

        Assert.Equal("b1", await NextAsync(service));
        Assert.Equal("a:1 b:1", Calls(a, b));
        Assert.Equal("a1", await NextAsync(service));
        Assert.Equal("a:2 b:1", Calls(a, b));
    }

    [Fact]
    public async Task When_no_provider_gave_a_list_the_first_exception_is_thrown_on()
    {
        var a = new ScriptedProvider("a", _ => throw new FormatException("source broken"), Answer("a1"));
        var b = new ScriptedProvider("b", Fail());
        var c = new ScriptedProvider("c", _ => throw new NotSupportedException("another one"));
        using var service = new ProxyService(new ScriptedPinger("a1"), null, [a, b, c]);

        var thrown = await Assert.ThrowsAsync<FormatException>(() => NextAsync(service));

        Assert.Equal("source broken", thrown.Message);
        Assert.Equal("a:1 b:1 c:1", Calls(a, b, c));
        Assert.Equal("a1", await NextAsync(service));
    }

    [Fact]
    public async Task Where_a_list_was_there_but_no_answer_the_exception_of_another_provider_is_not_thrown()
    {
        var a = new ScriptedProvider("a", _ => throw new FormatException("source broken"));
        var b = new ScriptedProvider("b", Answer("b1"));
        using var service = new ProxyService(new ScriptedPinger(), null, [a, b]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => NextAsync(service));

        Assert.Equal("a:1 b:2", Calls(a, b));
    }

    [Fact]
    public async Task A_cancelled_call_passes_no_provider_over()
    {
        var never = new TaskCompletionSource<GetProxiesResult>();
        using var caller = new CancellationTokenSource();
        var a = new ScriptedProvider("a", _ => never.Task.WaitAsync(caller.Token), Answer("a1"));
        var b = new ScriptedProvider("b", Answer("b1"));
        using var service = new ProxyService(new ScriptedPinger("a1", "b1"), null, [a, b]);
        var call = service.GetNewProxyAsync(MaxPing, caller.Token);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScriptedRoute.Limited(call));
        Assert.Equal("a:1 b:0", Calls(a, b));
        Assert.Equal("a1", await NextAsync(service));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task A_proxy_with_an_impossible_port_is_dropped(int port)
    {
        var a = new ScriptedProvider(
            "a",
            _ => Task.FromResult(GetProxiesResult.Success([Proxy("bad", port), Proxy("low", 1), Proxy("high", 65535)]))
        );
        var pinger = new ScriptedPinger("low", "high");
        using var service = new ProxyService(pinger, null, [a]);

        Assert.Equal("low", await NextAsync(service));
        Assert.Equal("high", await NextAsync(service));
        Assert.Equal("low high", pinger.Asked);
    }

    [Fact]
    public async Task A_proxy_with_an_IPv6_host_is_handed_out()
    {
        var a = new ScriptedProvider("a", Answer("2001:4860:4860::8888"));
        using var service = new ProxyService(new ScriptedPinger("2001:4860:4860::8888"), null, [a]);

        Assert.Equal("[2001:4860:4860::8888]", await NextAsync(service));
    }

    [Fact]
    public void ProxyScrape_is_asked_for_http_proxies_alone()
    {
        Assert.Contains("&protocol=http&", ProxyScrapeProvider.ApiUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Calls_that_wait_when_the_service_is_disposed_end()
    {
        var list = new TaskCompletionSource<GetProxiesResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = new ScriptedProvider("a", _ => list.Task);
        var service = new ProxyService(new ScriptedPinger("a1"), null, [a]);
        var fetching = NextAsync(service);
        var waiting = NextAsync(service);
        var waitingToo = NextAsync(service);
        Assert.Equal("a:1", Calls(a));

        service.Dispose();
        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waitingToo);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => NextAsync(service));
        Assert.Throws<ObjectDisposedException>(service.Reset);
        Assert.False(fetching.IsCompleted);
        list.SetResult(Proxies(["a1"]));
        Assert.Equal("a1", await fetching);
    }

    private static async Task<string> NextAsync(ProxyService service)
    {
        var call = service.GetNewProxyAsync(MaxPing);
        await ScriptedRoute.Limited(call);
        return (await call).Address!.Host;
    }

    private static string Calls(params ScriptedProvider[] providers) =>
        string.Join(' ', providers.Select(provider => $"{provider.Name}:{provider.Calls}"));

    private static Func<int, Task<GetProxiesResult>> Answer(params string[] hosts) => _ => Task.FromResult(Proxies(hosts));

    private static Func<int, Task<GetProxiesResult>> Fail() => _ => Task.FromResult(GetProxiesResult.Failed("down"));

    private static Task<GetProxiesResult> Throw(string how) =>
        how switch
        {
            "at once" => throw new FormatException("source broken"),
            "later" => Task.FromException<GetProxiesResult>(new FormatException("source broken")),
            _ => Task.FromException<GetProxiesResult>(new OperationCanceledException("source broken")),
        };

    private static GetProxiesResult Proxies(string[] hosts) =>
        GetProxiesResult.Success([.. hosts.Select(host => Proxy(host, 3128))]);

    private static ProxyModel Proxy(string host, int port) => new() { Host = host, Port = port };

    // Gives its answers in turn, and the last one again to every later call; each is told the number of its call. It yields, so that
    // a call without an end does not keep the test's thread, and ends such a call far above the ten that are allowed.
    private sealed class ScriptedProvider(string name, params Func<int, Task<GetProxiesResult>>[] answers) : IProxyProvider
    {
        private const int MostCalls = 100;

        private int _calls;

        public string Name => name;

        public int Calls => Volatile.Read(ref _calls);

        public Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call > MostCalls)
                Assert.Fail("The provider is asked without an end.");
            var answer = answers[Math.Min(call, answers.Length) - 1](call);
            return answer.IsCompletedSuccessfully ? YieldedAsync(answer) : answer;
        }

        private static async Task<GetProxiesResult> YieldedAsync(Task<GetProxiesResult> answer)
        {
            await Task.Yield();
            return await answer;
        }
    }

    // Ends a call that would ping for ever.
    private sealed class ScriptedPinger(params string[] answering) : IPinger
    {
        private const int MostPings = 200;

        private readonly ConcurrentQueue<string> _asked = new();
        private volatile string[] _answering = answering;

        public string Asked => string.Join(' ', _asked);

        public void Answers(params string[] hosts) => _answering = hosts;

        public int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout) =>
            throw new NotSupportedException();

        public Task<int> PingAsync(
            string host,
            int attempts = 3,
            int timeout = NetConstants.PingDefaultTimeout,
            CancellationToken cancellationToken = default
        )
        {
            _asked.Enqueue(host);
            if (_asked.Count > MostPings)
                throw new NotSupportedException("The call does not end.");
            return Task.FromResult(_answering.Contains(host) ? 1 : NetConstants.PingFailedValue);
        }
    }
}

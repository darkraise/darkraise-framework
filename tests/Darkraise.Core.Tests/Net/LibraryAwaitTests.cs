using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using Darkraise.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;
using Darkraise.Net.Models;
using Darkraise.Net.Routing;
using Darkraise.Net.Watching;
using Darkraise.Tests.Net.Http;
using Darkraise.Tests.Net.Routing;

namespace Darkraise.Tests.Net;

// No await of the folder resumes on the caller's context: a caller that blocks on a call from its own thread, as a window
// does, would otherwise wait for itself. The compiler sees every await; the calls below show that its rule means that.
public sealed class LibraryAwaitTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private static readonly PingProbe Answered = new(IPStatus.Success, new IPAddress(new byte[] { 192, 0, 2, 1 }), 1);

    [Fact]
    public void The_build_fails_on_an_await_that_names_no_context()
    {
        var lines = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Net/.editorconfig"));

        Assert.Equal(["[*.cs]", "dotnet_diagnostic.CA2007.severity = error"], lines);
    }

    [Fact]
    public async Task RestClient_posts_nothing_to_the_callers_context()
    {
        var released = Gate();
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(
                async (_, _) =>
                {
                    await released.Task.ConfigureAwait(false);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
                }
            )
        );
        var request = client.Get("item").Build();

        var posts = await PostsOfAsync(() => client.ExecuteAsync(request), released.SetResult);

        Assert.Equal(0, posts);
    }

    // The first await that has to wait is the one that would come back, so each part of a call gets its turn to be that.
    [Theory]
    [InlineData("authenticator")]
    [InlineData("request middleware")]
    [InlineData("response middleware")]
    [InlineData("retry")]
    public async Task RestClient_posts_nothing_whatever_part_of_a_call_waits(string part)
    {
        var released = Gate();
        var clock = new ManualClock();
        var options = new RestClientOptions
        {
            BaseUrl = new Uri("http://stub.test/"),
            Authenticator = PartOf("authenticator"),
            Retry = new RetryOptions { MaxRetries = 1 },
        };
        var handler = new ScriptedHandler(
            ScriptedHandler.Respond(part == "retry" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK),
            ScriptedHandler.Respond(HttpStatusCode.OK)
        );
        using var client = new RestClient(options, clock, handler);
        client.Middleware.AddRequest(PartOf("request middleware"));
        client.Middleware.AddResponse(PartOf("response middleware"));

        var posts = await PostsOfAsync(
            () => client.Get("item").ExecuteAsync(),
            () =>
            {
                if (part == "retry")
                    clock.Advance(TimeSpan.FromMinutes(1));
                else
                    released.SetResult();
            }
        );

        Assert.Equal(0, posts);
        Assert.Equal(part == "retry" ? 2 : 1, handler.Calls);

        WaitingPart PartOf(string name) => new(name == part ? released.Task : Task.CompletedTask);
    }

    // The first attempt fails at once, so what the call waits for is the pause before the second.
    [Fact]
    public async Task RetryPolicy_posts_nothing_to_the_callers_context()
    {
        var clock = new ManualClock();
        var policy = new RetryPolicy(new RetryOptions { MaxRetries = 1 }, clock);
        using var client = ScriptedHandler.Client(new ScriptedHandler());
        var request = client.Get("item").Build();
        var statuses = new Queue<HttpStatusCode>([HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);

        var posts = await PostsOfAsync(
            () => policy.ExecuteAsync(request, () => Task.FromResult(new HttpResponseMessage(statuses.Dequeue()))),
            () => clock.Advance(TimeSpan.FromMinutes(1))
        );

        Assert.Equal(0, posts);
        Assert.Empty(statuses);
    }

    // The ping goes on until the test lets it end, also when its token is cancelled, so the stop has to wait.
    [Fact]
    public async Task PingWatcher_posts_nothing_to_the_callers_context()
    {
        var sent = Gate();
        var released = Gate();
        using var watcher = new PingWatcher(
            new PingWatcherOptions(),
            async (_, _) =>
            {
                sent.TrySetResult();
                await released.Task.ConfigureAwait(false);
                return Answered;
            },
            new ManualClock()
        );
        await watcher.StartAsync("192.0.2.1");
        await sent.Task.WaitAsync(Guard);

        var posts = await PostsOfAsync(watcher.StopAsync, released.SetResult);

        Assert.Equal(0, posts);
    }

    // With an address the first probes are sent inside the call, and with a name after its lookup.
    [Theory]
    [InlineData("192.0.2.9")]
    [InlineData("host.test")]
    public async Task RouteTracer_posts_nothing_to_the_callers_context(string destination)
    {
        var resolved = Gate();
        var answered = Gate();
        var route = new ScriptedRoute(
            async (_, _) =>
            {
                await answered.Task.ConfigureAwait(false);
                return ScriptedRoute.Lost;
            }
        )
        {
            Lookup = new DnsLookup(
                async (_, _) =>
                {
                    await resolved.Task.ConfigureAwait(false);
                    return [ScriptedRoute.Destination];
                },
                (address, _) => Task.FromResult(ScriptedRoute.NameOf(address))
            ),
        };
        using var tracer = route.CreateTracer(maxHops: 2, destination: destination);
        InlinePostContext context;
        Task starting;
        using (InlinePostContext.Install(out context))
            starting = tracer.StartAsync();

        Assert.Equal(destination == "192.0.2.9", starting.IsCompleted);
        resolved.SetResult();
        await starting.WaitAsync(Guard);
        await route.StepWhenArmedAsync(1);
        await ScriptedRoute.UntilAsync(() => route.Sent.Length == 2);
        var posts = await PostsOfAsync(tracer.StopAsync, answered.SetResult);

        Assert.Equal(0, posts);
        Assert.Equal(0, context.Posts);
    }

    // One call fetches the list, and the other one waits for its turn.
    [Fact]
    public async Task ProxyService_posts_nothing_to_the_callers_context()
    {
        var released = Gate();
        var answered = Gate();
        using var pinger = SlowPinger(answered.Task);
        using var service = new ProxyService(pinger, null, [new SlowProvider(released.Task)]);

        var posts = await PostsOfAsync(
            () => Task.WhenAll(service.GetNewProxyAsync(), service.GetNewProxyAsync()),
            () =>
            {
                released.SetResult();
                answered.SetResult();
            }
        );

        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task DnsHelper_posts_nothing_to_the_callers_context()
    {
        var released = Gate();
        var address = new IPAddress(new byte[] { 192, 0, 2, 1 });
        var lookup = new DnsLookup(
            async (_, _) =>
            {
                await released.Task.ConfigureAwait(false);
                return [address];
            },
            async (_, _) =>
            {
                await released.Task.ConfigureAwait(false);
                return "host.test";
            }
        );

        var posts = await PostsOfAsync(
            () =>
                Task.WhenAll(
                    DnsHelper.ResolveAsync("host.test", lookup, CancellationToken.None),
                    DnsHelper.ResolveAsync("192.0.2.1", lookup, CancellationToken.None),
                    DnsHelper.TryResolveAsync("host.test", lookup, CancellationToken.None),
                    DnsHelper.ResolveHostnameAsync("host.test", lookup, CancellationToken.None),
                    DnsHelper.ResolveAddressAsync(address, lookup, CancellationToken.None)
                ),
            released.SetResult
        );

        Assert.Equal(0, posts);
    }

    // The second call waits for the first one's turn to end.
    [Fact]
    public async Task Pinger_posts_nothing_to_the_callers_context()
    {
        var released = Gate();
        using var pinger = SlowPinger(released.Task);

        var posts = await PostsOfAsync(
            () => Task.WhenAll(pinger.PingAsync("host.test"), pinger.PingAsync("host.test")),
            released.SetResult
        );

        Assert.Equal(0, posts);
    }

    // A poll is the one call that comes back: who reports into a window has no other way to get there.
    [Fact]
    public async Task PollResultsAsync_reports_on_the_callers_context()
    {
        var route = ScriptedRoute.OfLength(9);
        using var tracer = route.CreateTracer(maxHops: 1);
        await tracer.StartAsync();
        await route.ArmedAsync(1);
        var clock = new ManualClock();
        using var watcher = new PingWatcher(
            new PingWatcherOptions { IntervalMs = 60_000, PollingIntervalMs = 100 },
            (_, _) => Task.FromResult(Answered),
            clock
        );
        await watcher.StartAsync("192.0.2.1");
        await ScriptedRoute.UntilAsync(() => clock.Armed == 1);

        var tracerPosts = await PostsAtFirstReportAsync<IReadOnlyList<HopInfo>>(
            (progress, token) => tracer.PollResultsAsync(100, progress, token),
            route.Clock,
            () => route.Clock.Armed == 2
        );
        var watcherPosts = await PostsAtFirstReportAsync<PingWatchResult>(
            watcher.PollResultsAsync,
            clock,
            () => clock.Armed == 2
        );

        Assert.Equal(1, tracerPosts);
        Assert.Equal(1, watcherPosts);
    }

    // How often a poll that began on a context had come back to it at its first report. A context that runs what is posted at once is
    // no longer there for the second.
    private static async Task<int> PostsAtFirstReportAsync<T>(
        Func<IProgress<T>, CancellationToken, Task> poll,
        ManualClock clock,
        Func<bool> waits
    )
    {
        using var ended = new CancellationTokenSource();
        Task polling;
        Reports<T> reports;
        using (InlinePostContext.Install(out var context))
        {
            reports = new Reports<T>(context);
            polling = poll(reports, ended.Token);
        }

        await ScriptedRoute.UntilAsync(waits);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await ScriptedRoute.UntilAsync(() => reports.Posts.Length == 1);
        await ended.CancelAsync();
        try
        {
            await polling.WaitAsync(Guard);
        }
        catch (OperationCanceledException) { }

        return Assert.Single(reports.Posts);
    }

    // Makes the call on a thread that has a context, lets what it waits for happen on another one, and tells how much of the
    // call came back to the context. A call that waits for nothing would say nothing, so it fails.
    private static async Task<int> PostsOfAsync(Func<Task> call, Action release)
    {
        InlinePostContext context;
        Task pending;
        using (InlinePostContext.Install(out context))
            pending = call();

        Assert.False(pending.IsCompleted);
        release();
        await pending.WaitAsync(Guard);
        return context.Posts;
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Pinger SlowPinger(Task released) =>
        new(
            (_, _) => throw new NotSupportedException(),
            async (_, _, _) =>
            {
                await released.ConfigureAwait(false);
                return Answered;
            }
        );

    private sealed class WaitingPart(Task released) : IAuthenticator, IRequestMiddleware, IResponseMiddleware
    {
        public ValueTask AuthenticateAsync(HttpRequestMessage request) => new(released);

        public ValueTask ProcessAsync(HttpRequestMessage request) => new(released);

        public ValueTask ProcessAsync(HttpResponseMessage response) => new(released);
    }

    private sealed class SlowProvider(Task released) : IProxyProvider
    {
        public string Name => "slow";

        public async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
        {
            await released.ConfigureAwait(false);
            return GetProxiesResult.Success([
                new ProxyModel { Host = "192.0.2.1", Port = 8080 },
                new ProxyModel { Host = "192.0.2.1", Port = 8081 },
            ]);
        }
    }

    private sealed class Reports<T>(InlinePostContext context) : IProgress<T>
    {
        private readonly ConcurrentQueue<int> _posts = new();

        public int[] Posts => [.. _posts];

        public void Report(T value) => _posts.Enqueue(context.Posts);
    }
}

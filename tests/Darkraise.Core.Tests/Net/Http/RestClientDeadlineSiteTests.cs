using System.Net;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;

namespace Darkraise.Tests.Net.Http;

// Timeouts against a server that takes its time. The client's clock is the test's: the server says that it has the request, the
// clock moves, and only then the server goes on.
public sealed class RestClientDeadlineSiteTests
{
    // A hang bound only: every deadline of these tests runs on a clock that the test moves.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1.0);

    [Fact]
    public async Task A_request_with_a_longer_timeout_outlives_the_clients()
    {
        var slow = new SlowAnswer();
        await using var site = new HttpSite(slow.AnswerAsync);
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(5));

        var call = client.Get(site.Url).WithTimeout(TimeSpan.FromSeconds(60)).ExecuteAsync();
        await slow.Asked.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromSeconds(60) - OneMillisecond);
        slow.Release();

        Assert.Equal("at last", (await call.WaitAsync(Bound)).Content);
    }

    [Fact]
    public async Task A_request_with_a_shorter_timeout_ends_before_the_clients()
    {
        var slow = new SlowAnswer();
        await using var site = new HttpSite(slow.AnswerAsync);
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(60));

        var call = client.Get(site.Url).WithTimeout(TimeSpan.FromSeconds(5)).ExecuteAsync();
        await slow.Asked.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.False(call.IsCompleted);
        clock.Advance(OneMillisecond);

        AssertTimedOut("The request timed out after 5 seconds.", (await call.WaitAsync(Bound)).ErrorException);
    }

    [Fact]
    public async Task A_request_without_a_limit_outlives_the_clients()
    {
        var slow = new SlowAnswer();
        await using var site = new HttpSite(slow.AnswerAsync);
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(5));

        var call = client.Get(site.Url).WithTimeout(Timeout.InfiniteTimeSpan).ExecuteAsync();
        await slow.Asked.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromDays(100));
        slow.Release();

        Assert.Equal("at last", (await call.WaitAsync(Bound)).Content);
    }

    // On the real clock, which no other test here waits on: .NET's client must have no limit of its own.
    [Theory]
    [InlineData(60_000)]
    [InlineData(Timeout.Infinite)]
    public async Task The_clients_timeout_cuts_no_longer_one_on_the_real_clock_either(int milliseconds)
    {
        var slow = new SlowAnswer();
        await using var site = new HttpSite(slow.AnswerAsync);
        using var client = Client(new ManualClock(), TimeSpan.FromMilliseconds(250));

        var call = client.Get(site.Url).WithTimeout(TimeSpan.FromMilliseconds(milliseconds)).ExecuteAsync();
        await slow.Asked.WaitAsync(Bound);
        await Task.Delay(500);
        slow.Release();

        Assert.Equal("at last", (await call.WaitAsync(Bound)).Content);
    }

    [Fact]
    public async Task A_read_of_a_request_without_a_limit_outlives_the_clients()
    {
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            call.Response.SendChunked = true;
            await call.Response.OutputStream.WriteAsync("one "u8.ToArray(), call.Stopped);
            await call.Response.OutputStream.FlushAsync(call.Stopped);
            await goOn.Task.WaitAsync(call.Stopped);
            await call.Response.OutputStream.WriteAsync("two"u8.ToArray(), call.Stopped);
            call.Response.Close();
        });
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(5));
        var request = new RestRequest(HttpMethod.Get, site.Url) { Timeout = Timeout.InfiniteTimeSpan };

        await using var response = await client.OpenResponseAsync(request).WaitAsync(Bound);
        var first = new byte[4];
        await response.Content.ReadExactlyAsync(first).AsTask().WaitAsync(Bound);
        Assert.Equal("one ", Encoding.UTF8.GetString(first));

        using var rest = new StreamReader(response.Content);
        var read = rest.ReadToEndAsync();
        clock.Advance(TimeSpan.FromDays(100));
        goOn.SetResult();

        Assert.Equal("two", await read.WaitAsync(Bound));
    }

    [Fact]
    public async Task One_deadline_holds_for_all_steps_of_a_redirect()
    {
        var steps = new Dictionary<string, SlowAnswer>
        {
            ["/one"] = new(302, "Location: /two"),
            ["/two"] = new(307, "Location: /three"),
            ["/three"] = new(),
        };
        await using var site = new HttpSite(call => steps[call.Request.Target].AnswerAsync(call));
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(60));

        var call = client.Get($"{site.Url}one").ExecuteAsync();
        foreach (var step in new[] { "/one", "/two" })
        {
            await steps[step].Asked.WaitAsync(Bound);
            clock.Advance(TimeSpan.FromSeconds(25));
            steps[step].Release();
        }

        await steps["/three"].Asked.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromSeconds(10) - OneMillisecond);
        Assert.False(call.IsCompleted);
        clock.Advance(OneMillisecond);

        AssertTimedOut("The request timed out after 60 seconds.", (await call.WaitAsync(Bound)).ErrorException);
        Assert.Equal(3, site.Requests.Count);
    }

    [Fact]
    public async Task An_authenticator_that_fetches_its_token_puts_it_into_the_request()
    {
        await using var tokens = new HttpSite(call => call.AnswerAsync(200, "t-1"));
        await using var api = new HttpSite(call => call.AnswerAsync(200, "in"));
        using var fetch = new RestClient();
        using var client = Client(new ManualClock(), TimeSpan.FromSeconds(5));
        client.Options.Authenticator = new FetchingAuthenticator(fetch, tokens.Url);

        var response = await client.Get(api.Url).ExecuteAsync().WaitAsync(Bound);

        Assert.Equal("in", response.Content);
        Assert.Equal("Bearer t-1", Assert.Single(api.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task An_authenticator_whose_token_is_refused_ends_the_call_before_it_is_sent()
    {
        await using var tokens = new HttpSite(call => call.AnswerAsync(403));
        await using var api = new HttpSite(call => call.AnswerAsync(200, "in"));
        using var fetch = new RestClient();
        using var client = Client(new ManualClock(), TimeSpan.FromSeconds(5));
        client.Options.Authenticator = new FetchingAuthenticator(fetch, tokens.Url);

        var response = await client.Get(api.Url).ExecuteAsync().WaitAsync(Bound);

        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, Assert.IsType<HttpRequestException>(response.ErrorException).StatusCode);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task An_authenticator_whose_server_never_answers_ends_with_the_timeout()
    {
        var slow = new SlowAnswer();
        await using var tokens = new HttpSite(slow.AnswerAsync);
        await using var api = new HttpSite(call => call.AnswerAsync(200, "in"));
        using var fetch = new RestClient(new RestClientOptions { Timeout = Timeout.InfiniteTimeSpan });
        var clock = new ManualClock();
        using var client = Client(clock, TimeSpan.FromSeconds(5));
        client.Options.Authenticator = new FetchingAuthenticator(fetch, tokens.Url);

        var call = client.Get(api.Url).ExecuteAsync();
        await slow.Asked.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.False(call.IsCompleted);
        clock.Advance(OneMillisecond);

        AssertTimedOut("The request timed out after 5 seconds.", (await call.WaitAsync(Bound)).ErrorException);
        Assert.Empty(api.Requests);
    }

    private static RestClient Client(ManualClock clock, TimeSpan timeout) =>
        new(new RestClientOptions { Timeout = timeout }, clock);

    private static void AssertTimedOut(string message, Exception? error)
    {
        var cancelled = Assert.IsType<TaskCanceledException>(error);
        Assert.Equal(message, cancelled.Message);
        Assert.IsType<TimeoutException>(cancelled.InnerException);
    }

    /// <summary>One answer that waits until the test lets it go.</summary>
    private sealed class SlowAnswer(int status = 200, params string[] headers)
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Ends when the server has read the request.</summary>
        public Task Asked => _asked.Task;

        public void Release() => _released.SetResult();

        public async Task AnswerAsync(HttpSiteCall call)
        {
            _asked.TrySetResult();
            await _released.Task.WaitAsync(call.Stopped);
            await call.AnswerAsync(status, "at last", headers);
        }
    }

    private sealed class FetchingAuthenticator(RestClient fetch, string url) : IAuthenticator
    {
        public async ValueTask AuthenticateAsync(HttpRequestMessage request)
        {
            await using var body = await fetch.DownloadStreamAsync(new RestRequest(HttpMethod.Get, url)).ConfigureAwait(false);
            using var reader = new StreamReader(body);
            var token = await reader.ReadToEndAsync().ConfigureAwait(false);
            request.Headers.Authorization = new("Bearer", token);
        }
    }
}

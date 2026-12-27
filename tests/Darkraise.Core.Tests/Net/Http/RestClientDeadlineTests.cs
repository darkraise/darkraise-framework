using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientDeadlineTests
{
    // A hang bound only: every deadline of these tests runs on a clock that the test moves.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1.0);

    [Theory]
    [InlineData(5.0, 60.0, 60.0, "The request timed out after 60 seconds.")]
    [InlineData(60.0, 5.0, 5.0, "The request timed out after 5 seconds.")]
    [InlineData(60.0, 0.25, 0.25, "The request timed out after 0.25 seconds.")]
    [InlineData(5.0, null, 5.0, "The request timed out after 5 seconds.")]
    [InlineData(-0.001, 5.0, 5.0, "The request timed out after 5 seconds.")]
    public async Task A_requests_timeout_replaces_the_clients(double client, double? request, double effective, string message)
    {
        var clock = new ManualClock();
        using var restClient = Client(clock, new ScriptedHandler(ScriptedHandler.Stall()), TimeSpan.FromSeconds(client));

        var call = restClient.ExecuteAsync(Request(request is { } seconds ? TimeSpan.FromSeconds(seconds) : null));
        clock.Advance(TimeSpan.FromSeconds(effective) - OneMillisecond);
        Assert.False(call.IsCompleted);
        clock.Advance(OneMillisecond);

        var response = await call.WaitAsync(Bound);
        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.Equal(message, response.ErrorMessage);
        AssertTimedOut(message, response.ErrorException);
    }

    [Fact]
    public async Task An_infinite_timeout_of_a_request_bounds_nothing()
    {
        var clock = new ManualClock();
        using var client = Client(clock, new ScriptedHandler(ScriptedHandler.Stall()), TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource();

        var call = client.ExecuteAsync(Request(Timeout.InfiniteTimeSpan), stop.Token);
        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromDays(100));
        Assert.False(call.IsCompleted);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Bound));
    }

    [Fact]
    public async Task An_infinite_timeout_of_a_request_does_not_bound_a_read()
    {
        var clock = new ManualClock();
        using var client = Client(clock, StalledBody(), TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource();

        await using var response = await client.OpenResponseAsync(Request(Timeout.InfiniteTimeSpan));
        var read = response.Content.ReadAsync(new byte[1], stop.Token).AsTask();
        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromDays(100));
        Assert.False(read.IsCompleted);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Bound));
    }

    [Fact]
    public async Task A_longer_timeout_of_a_request_bounds_headers_and_body_together()
    {
        var clock = new ManualClock();
        using var client = Client(clock, StalledBody(), TimeSpan.FromSeconds(5));

        await using var response = await client.OpenResponseAsync(Request(TimeSpan.FromSeconds(60)));
        clock.Advance(TimeSpan.FromSeconds(30));
        var read = response.Content.ReadAsync(new byte[1]).AsTask();
        clock.Advance(TimeSpan.FromSeconds(30) - OneMillisecond);
        Assert.False(read.IsCompleted);
        clock.Advance(OneMillisecond);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Bound));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-2L)]
    [InlineData(2_147_483_648L)]
    public async Task A_timeout_that_is_none_is_refused_by_the_call(long milliseconds)
    {
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);
        var request = Request(TimeSpan.FromMilliseconds(milliseconds));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ExecuteAsync(request));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.OpenResponseAsync(request));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.DownloadStreamAsync(request));

        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-2L)]
    [InlineData(2_147_483_648L)]
    public void A_timeout_that_is_none_is_refused_by_the_constructor(long milliseconds)
    {
        var options = new RestClientOptions { Timeout = TimeSpan.FromMilliseconds(milliseconds) };

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var client = new RestClient(options);
        });
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(1L)]
    [InlineData(2_147_483_647L)]
    public void The_constructor_takes_every_other_timeout(long milliseconds)
    {
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromMilliseconds(milliseconds) });

        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), client.Options.Timeout);
    }

    [Fact]
    public async Task A_streamed_call_throws_the_timeout()
    {
        var clock = new ManualClock();
        var handler = new ScriptedHandler(ScriptedHandler.Stall(), ScriptedHandler.Stall());
        using var client = Client(clock, handler, TimeSpan.FromSeconds(5));

        var open = client.OpenResponseAsync(Request());
        clock.Advance(TimeSpan.FromSeconds(5));
        AssertTimedOut("The request timed out after 5 seconds.", await Record.ExceptionAsync(() => open.WaitAsync(Bound)));

        var download = client.DownloadStreamAsync(Request());
        clock.Advance(TimeSpan.FromSeconds(5));
        AssertTimedOut("The request timed out after 5 seconds.", await Record.ExceptionAsync(() => download.WaitAsync(Bound)));
    }

    [Fact]
    public async Task The_text_of_a_timeout_does_not_depend_on_the_culture()
    {
        var clock = new ManualClock();
        using var client = Client(clock, new ScriptedHandler(ScriptedHandler.Stall()), TimeSpan.FromSeconds(1.5));

        Task<RestResponse>? call = null;
        TestCulture.RunUnderGerman(() => call = client.ExecuteAsync(Request()));
        clock.Advance(TimeSpan.FromSeconds(1.5));

        var response = await call!.WaitAsync(Bound);
        Assert.Equal("The request timed out after 1.5 seconds.", response.ErrorMessage);
    }

    [Fact]
    public async Task A_cancellation_by_the_caller_is_not_called_a_timeout()
    {
        var clock = new ManualClock();
        using var client = Client(clock, new ScriptedHandler(ScriptedHandler.Stall()), TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource();

        var open = client.OpenResponseAsync(Request(), stop.Token);
        await stop.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(Bound));
        Assert.IsNotType<TimeoutException>(error.InnerException);
    }

    [Fact]
    public async Task An_authenticator_that_never_ends_does_not_hang_the_call()
    {
        var clock = new ManualClock();
        var never = new TaskCompletionSource();
        var handler = new ScriptedHandler();
        using var client = Client(clock, handler, TimeSpan.FromSeconds(5));
        client.Options.Authenticator = new HangingAuthenticator(never.Task);
        var middleware = new CountingMiddleware();
        client.Middleware.AddRequest(middleware);

        var call = client.ExecuteAsync(Request());
        Assert.False(call.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(5));

        var response = await call.WaitAsync(Bound);
        AssertTimedOut("The request timed out after 5 seconds.", response.ErrorException);
        Assert.Equal(0, middleware.Calls);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_caller_can_cancel_while_an_authenticator_hangs()
    {
        var never = new TaskCompletionSource();
        var handler = new ScriptedHandler();
        using var client = Client(new ManualClock(), handler, TimeSpan.FromSeconds(5));
        client.Options.Authenticator = new HangingAuthenticator(never.Task);
        using var stop = new CancellationTokenSource();

        var call = client.ExecuteAsync(Request(), stop.Token);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Bound));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public Task The_failure_of_an_abandoned_authenticator_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var clock = new ManualClock();
            var never = new TaskCompletionSource();
            using var client = Client(clock, new ScriptedHandler(), TimeSpan.FromSeconds(5));
            client.Options.Authenticator = new HangingAuthenticator(never.Task);

            var call = client.ExecuteAsync(Request());
            clock.Advance(TimeSpan.FromSeconds(5));
            await call.WaitAsync(Bound);
            never.SetException(late);
        });

    [Theory]
    [InlineData("InvalidOperation", false)]
    [InlineData("InvalidOperation", true)]
    [InlineData("HttpRequest", false)]
    [InlineData("HttpRequest", true)]
    [InlineData("Cancelled", false)]
    [InlineData("Cancelled", true)]
    public async Task What_an_authenticator_throws_ends_the_call_as_it_is(string kind, bool isLate)
    {
        Exception thrown = kind switch
        {
            "InvalidOperation" => new InvalidOperationException("no key"),
            "HttpRequest" => new HttpRequestException("refused", null, HttpStatusCode.Unauthorized),
            _ => new OperationCanceledException("a token of its own"),
        };
        var handler = new ScriptedHandler();
        using var client = ScriptedHandler.Client(handler);
        client.Options.Authenticator = new FailingAuthenticator(thrown, isLate);

        // Transport failures and cancellations are what a buffered call reports in its response.
        if (kind == "InvalidOperation")
            Assert.Same(thrown, await Record.ExceptionAsync(() => client.ExecuteAsync(Request())));
        else
            Assert.Same(thrown, (await client.ExecuteAsync(Request())).ErrorException);

        Assert.Same(thrown, await Record.ExceptionAsync(() => client.OpenResponseAsync(Request())));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task The_wait_before_a_retry_counts_against_no_timeout()
    {
        var clock = new ManualClock();
        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ScriptedHandler(
            (_, _) =>
            {
                var busy = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                busy.Headers.Add("Retry-After", "20");
                return Task.FromResult(busy);
            },
            (request, cancellationToken) =>
            {
                again.SetResult();
                return ScriptedHandler.Stall()(request, cancellationToken);
            }
        );
        var retry = new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.Zero };
        using var client = new RestClient(
            new RestClientOptions { Timeout = TimeSpan.FromSeconds(5), Retry = retry },
            clock,
            handler
        );

        var call = client.ExecuteAsync(Request());
        clock.Advance(TimeSpan.FromSeconds(20));
        await again.Task.WaitAsync(Bound);
        clock.Advance(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.False(call.IsCompleted);
        clock.Advance(OneMillisecond);

        AssertTimedOut("The request timed out after 5 seconds.", (await call.WaitAsync(Bound)).ErrorException);
        Assert.Equal(2, handler.Calls);
    }

    private static RestClient Client(ManualClock clock, ScriptedHandler handler, TimeSpan timeout) =>
        new(new RestClientOptions { Timeout = timeout }, clock, handler);

    private static RestRequest Request(TimeSpan? timeout = null) =>
        new(HttpMethod.Get, "http://stub.test/") { Timeout = timeout };

    private static ScriptedHandler StalledBody() =>
        new(ScriptedHandler.Respond(HttpStatusCode.OK, new StreamContent(new StalledStream())));

    private static void AssertTimedOut(string message, Exception? error)
    {
        var cancelled = Assert.IsType<TaskCanceledException>(error);
        Assert.Equal(message, cancelled.Message);
        Assert.Equal(message, Assert.IsType<TimeoutException>(cancelled.InnerException).Message);
    }

    private sealed class HangingAuthenticator(Task never) : IAuthenticator
    {
        public ValueTask AuthenticateAsync(HttpRequestMessage request) => new(never);
    }

    private sealed class FailingAuthenticator(Exception error, bool isLate) : IAuthenticator
    {
        public async ValueTask AuthenticateAsync(HttpRequestMessage request)
        {
            if (isLate)
                await Task.Delay(1);
            throw error;
        }
    }

    private sealed class CountingMiddleware : IRequestMiddleware
    {
        public int Calls { get; private set; }

        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

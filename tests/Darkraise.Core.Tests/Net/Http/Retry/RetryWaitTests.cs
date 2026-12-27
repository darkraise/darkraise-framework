using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http.Retry;

// The jitter takes half to one and a half of the back-off, so no test names its exact length.
public sealed class RetryWaitTests
{
    // A hang bound only: every wait of these tests runs on a clock that the test moves.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1.0);

    [Fact]
    public async Task The_wait_is_what_the_server_asks_for_in_seconds()
    {
        var run = new Run(new RetryOptions { BaseDelay = TimeSpan.Zero }, Answer("20"), Answer());

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(20) - OneMillisecond);
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
        Assert.Equal(2, run.Calls);
    }

    [Fact]
    public async Task The_wait_is_what_the_server_asks_for_with_a_date()
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.Zero },
            Answer("Fri, 16 Oct 2026 01:00:20 GMT"),
            Answer("Fri, 16 Oct 2026 00:59:00 GMT"),
            Answer()
        );
        // The clock begins on 16 October 2026 at midnight.
        run.Clock.Advance(TimeSpan.FromHours(1));

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(20) - OneMillisecond);
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(OneMillisecond);

        // The second date has passed, so nothing is waited for.
        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
        Assert.Equal(3, run.Calls);
    }

    [Theory]
    [InlineData("31")]
    [InlineData("4000000000")]
    [InlineData("99999999999999999999")]
    [InlineData("Fri, 16 Oct 2026 00:00:31 GMT")]
    [InlineData("Fri, 31 Dec 9999 23:59:59 GMT")]
    public async Task A_longer_wait_than_allowed_is_cut_to_the_limit(string retryAfter)
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.Zero, MaxDelay = TimeSpan.FromSeconds(30) },
            Answer(retryAfter),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(30) - OneMillisecond);
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
        Assert.Equal(2, run.Calls);
    }

    [Fact]
    public async Task A_wait_as_long_as_allowed_is_waited_for()
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.Zero, MaxDelay = TimeSpan.FromSeconds(30) },
            Answer("30"),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("soon")]
    [InlineData("")]
    [InlineData("1.5")]
    [InlineData("Thu, 15 Oct 2026 23:59:00 GMT")]
    [InlineData("Fri, 41 Oct 2026 00:01:00 GMT")]
    public async Task A_longer_back_off_wins(string retryAfter)
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.FromSeconds(10), Strategy = BackoffStrategy.Fixed },
            Answer(retryAfter),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(TimeSpan.FromSeconds(10) + OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Fact]
    public async Task An_infinite_limit_cuts_nothing()
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.FromSeconds(1), MaxDelay = Timeout.InfiniteTimeSpan },
            Answer("100000"),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(99_999));
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(TimeSpan.FromSeconds(1));

        // The second back-off is two seconds, give or take one.
        await run.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1) - OneMillisecond);
        Assert.Equal(2, run.Calls);
        run.Clock.Advance(TimeSpan.FromSeconds(2) + OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Theory]
    [InlineData("4294968", true)]
    [InlineData("99999999999999999999", true)]
    [InlineData("4294968", false)]
    public async Task No_wait_is_longer_than_a_timer_can_hold(string retryAfter, bool infinite)
    {
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.Zero, MaxDelay = infinite ? Timeout.InfiniteTimeSpan : TimeSpan.MaxValue },
            Answer(retryAfter),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromMilliseconds(uint.MaxValue - 2L));
        Assert.Equal(1, run.Calls);
        run.Clock.Advance(OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Theory]
    [InlineData(BackoffStrategy.Fixed)]
    [InlineData(BackoffStrategy.Linear)]
    [InlineData(BackoffStrategy.Exponential)]
    public async Task A_back_off_that_overflows_is_cut_to_the_limit(BackoffStrategy strategy)
    {
        var run = new Run(
            new RetryOptions
            {
                BaseDelay = TimeSpan.MaxValue,
                MaxDelay = TimeSpan.FromSeconds(10),
                Strategy = strategy,
            },
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            Answer()
        );

        var call = run.StartAsync();
        run.Clock.Advance(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.Equal(1, run.Calls);
        // The jitter alone knows when the first wait ends, so the second answer is held until the clock stands still again:
        // otherwise the second wait would begin somewhere on the way.
        var held = new TaskCompletionSource();
        run.Held = held.Task;
        run.Clock.Advance(TimeSpan.FromSeconds(5) + OneMillisecond);
        held.SetResult();
        await run.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.Equal(2, run.Calls);
        run.Clock.Advance(TimeSpan.FromSeconds(5) + OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Fact]
    public async Task A_client_waits_on_its_own_clock()
    {
        var clock = new ManualClock();
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Answer("20")), ScriptedHandler.Respond(HttpStatusCode.OK));
        using var client = new RestClient(
            new RestClientOptions { Retry = new RetryOptions { BaseDelay = TimeSpan.Zero } },
            clock,
            handler
        );

        var call = client.ExecuteAsync(new RestRequest(HttpMethod.Get, "http://stub.test/"));
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(20) - OneMillisecond);
        Assert.Equal(1, handler.Calls);
        clock.Advance(OneMillisecond);

        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task A_wait_can_be_cancelled()
    {
        var run = new Run(new RetryOptions { BaseDelay = TimeSpan.Zero }, Answer("20"));
        using var stop = new CancellationTokenSource();

        var call = run.StartAsync(stop.Token);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(Bound));
        Assert.Equal(1, run.Calls);
    }

    [Fact]
    public async Task A_predicate_that_throws_ends_the_call_and_the_response()
    {
        var body = new DisposeProbe();
        var thrown = new InvalidOperationException("from the predicate");
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.Zero, ShouldRetry = _ => throw thrown },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = body }
        );

        Assert.Same(thrown, await Record.ExceptionAsync(() => run.StartAsync()));
        Assert.True(body.IsDisposed);
        Assert.Equal(1, run.Calls);
    }

    // An open answer would keep its connection through every pause.
    [Fact]
    public async Task The_answer_of_a_failed_attempt_is_let_go_before_the_wait()
    {
        var body = new DisposeProbe();
        var run = new Run(
            new RetryOptions { BaseDelay = TimeSpan.FromSeconds(1) },
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = body },
            Answer()
        );

        var call = run.StartAsync();

        Assert.Equal(1, run.Calls);
        Assert.True(body.IsDisposed);
        run.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(HttpStatusCode.OK, (await call.WaitAsync(Bound)).StatusCode);
    }

    [Fact]
    public void The_options_refuse_what_means_nothing()
    {
        var options = new RetryOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRetries = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.BaseDelay = TimeSpan.FromTicks(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.BaseDelay = Timeout.InfiniteTimeSpan);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxDelay = TimeSpan.FromTicks(-1));

        Assert.Equal(3, options.MaxRetries);
        Assert.Equal(TimeSpan.FromSeconds(1), options.BaseDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), options.MaxDelay);
    }

    [Fact]
    public void The_options_take_zero_and_an_infinite_limit()
    {
        var options = new RetryOptions
        {
            MaxRetries = 0,
            BaseDelay = TimeSpan.Zero,
            MaxDelay = TimeSpan.Zero,
        };
        Assert.Equal(0, options.MaxRetries);
        Assert.Equal(TimeSpan.Zero, options.BaseDelay);
        Assert.Equal(TimeSpan.Zero, options.MaxDelay);

        options.MaxDelay = Timeout.InfiniteTimeSpan;
        Assert.Equal(Timeout.InfiniteTimeSpan, options.MaxDelay);
    }

    /// <summary>A 429 with the header, or without one a 200.</summary>
    private static HttpResponseMessage Answer(string? retryAfter = null)
    {
        if (retryAfter is null)
            return new HttpResponseMessage(HttpStatusCode.OK);

        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("body") };
        response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        return response;
    }

    private sealed class Run(RetryOptions options, params HttpResponseMessage[] answers)
    {
        private int _calls;

        public ManualClock Clock { get; } = new();

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>What every answer from now on waits for.</summary>
        public Task Held { get; set; } = Task.CompletedTask;

        public Task<HttpResponseMessage> StartAsync(CancellationToken cancellationToken = default) =>
            new RetryPolicy(options, Clock).ExecuteAsync(new RestRequest(HttpMethod.Get, "/"), AnswerAsync, cancellationToken);

        private async Task<HttpResponseMessage> AnswerAsync()
        {
            var answer = answers[Interlocked.Increment(ref _calls) - 1];
            await Held.ConfigureAwait(false);
            return answer;
        }
    }

    private sealed class DisposeProbe() : ByteArrayContent([])
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}

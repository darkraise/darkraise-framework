using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Tests.Net;

namespace Darkraise.Tests.Llm.Http;

public sealed class LlmTransportTests
{
    private const string Overloaded = """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""";
    private const string Good = """{"input_tokens":2095}""";

    [Fact]
    public async Task A_request_carries_the_body_the_key_and_the_headers()
    {
        var provider = new ScriptedProvider().Answer(200, Good);
        using var client = new TestClient(provider, options =>
        {
            options.BaseUrl = new Uri("https://proxy.test/api/v2/");
            options.Headers["test-place"] = "elsewhere";
            options.Headers["test-beta"] = "a,b";
        });

        var answer = await SendAsync(client, """{"model":"m"}""");

        Assert.True(answer.IsSuccessful);
        Assert.Equal(2095, JsonText.Long(answer.Value, "input_tokens"));
        var sent = Assert.Single(provider.Sent);
        Assert.Equal(
            ("POST", "https://proxy.test/api/v2/count?limit=1", """{"model":"m"}"""),
            (sent.Method, sent.Url, sent.Body)
        );
        Assert.Equal($"Bearer {TestOptions.Key}", sent.Headers["Authorization"]);
        Assert.Equal("application/json", sent.Headers["Content-Type"]);
        Assert.Equal("application/json", sent.Headers["Accept"]);
        Assert.Equal(
            ("2026-10-21", "elsewhere", "a,b"),
            (sent.Headers["test-version"], sent.Headers["test-place"], sent.Headers["test-beta"])
        );
    }

    [Fact]
    public async Task A_provider_with_a_header_of_its_own_gets_the_key_there()
    {
        var provider = new ScriptedProvider().Answer(200, Good).Answer(200, Good);
        using var named = new TestClient(provider, provider: TestClient.Provider with { KeyHeader = "x-goog-api-key" });
        using var open = new TestClient(provider, options => options.ApiKey = "", TestClient.Provider with { NeedsKey = false });

        await SendAsync(named);
        await SendAsync(open);

        Assert.Equal(TestOptions.Key, provider.Sent[0].Headers["x-goog-api-key"]);
        Assert.False(provider.Sent[0].Headers.ContainsKey("Authorization"));
        Assert.False(provider.Sent[1].Headers.ContainsKey("Authorization"));
    }

    [Theory]
    [InlineData(429, """{"error":{"type":"rate_limit_error"}}""", 2)]
    [InlineData(529, Overloaded, 2)]
    [InlineData(500, """{"error":{"type":"api_error"}}""", 2)]
    [InlineData(409, """{"error":{"type":"conflict_error"}}""", 2)]
    [InlineData(400, """{"error":{"type":"invalid_request_error"}}""", 1)]
    [InlineData(401, """{"error":{"type":"authentication_error"}}""", 1)]
    [InlineData(429, """{"error":{"type":"insufficient_quota","code":"credit_balance_exhausted"}}""", 1)]
    [InlineData(409, """{"error":{"code":"aborted"}}""", 1)]
    [InlineData(503, """{"error":{"type":"overloaded_error","details":{"error_code":"authorization_check_inconclusive"}}}""", 1)]
    public async Task What_the_body_says_decides_whether_an_error_is_tried_again(int status, string body, int requests)
    {
        var provider = new ScriptedProvider().Answer(status, body).Answer(200, Good);
        using var client = new TestClient(provider);

        var answer = await provider.RunAsync(SendAsync(client));

        Assert.Equal(requests, provider.Sent.Count);
        Assert.Equal(requests == 2, answer.IsSuccessful);
    }

    [Theory]
    [InlineData(400, "invalid_request_error", "true", 2)]
    [InlineData(402, "billing_error", "true", 1)]
    [InlineData(529, "overloaded_error", "false", 1)]
    [InlineData(529, "overloaded_error", "perhaps", 2)]
    public async Task The_advice_of_the_provider_wins_except_over_a_used_up_budget(
        int status,
        string type,
        string advice,
        int requests
    )
    {
        var body = $$$"""{"error":{"type":"{{{type}}}"}}""";
        var provider = new ScriptedProvider().Answer(status, body, $"x-should-retry: {advice}").Answer(200, Good);
        using var client = new TestClient(provider);

        await provider.RunAsync(SendAsync(client));

        Assert.Equal(requests, provider.Sent.Count);
    }

    [Theory]
    [InlineData("retry-after-ms: 1500", "Retry-After: 30", 1.5)]
    [InlineData("retry-after-ms: 700.0", null, 0.7)]
    [InlineData("retry-after-ms: soon", "Retry-After: 3", 3)]
    [InlineData("Retry-After: 60", null, 60)]
    [InlineData("Retry-After: Fri, 16 Oct 2026 00:00:20 GMT", null, 20)]
    [InlineData("Retry-After: Fri, 16 Oct 2026 05:00:20 GMT", "Date: Fri, 16 Oct 2026 05:00:00 GMT", 20)]
    [InlineData("Retry-After: 0", null, 0)]
    public async Task The_wait_is_the_one_the_provider_asks_for(string first, string? second, double seconds)
    {
        string[] headers = second is null ? [first] : [first, second];
        var provider = new ScriptedProvider().Answer(429, Overloaded, headers).Answer(200, Good);
        using var client = new TestClient(provider);

        Assert.True((await provider.RunAsync(SendAsync(client))).IsSuccessful);

        Assert.Equal([TimeSpan.Zero, TimeSpan.FromSeconds(seconds)], provider.Times);
    }

    // The clock of the provider can be behind that of this machine, so a date that has passed does not ask to come back at once.
    [Theory]
    [InlineData("Retry-After: Thu, 15 Oct 2026 23:59:50 GMT", null)]
    [InlineData("Retry-After: Fri, 16 Oct 2026 05:00:00 GMT", "Date: Fri, 16 Oct 2026 05:00:00 GMT")]
    public async Task A_date_that_has_passed_is_no_wish(string first, string? second)
    {
        string[] headers = second is null ? [first] : [first, second];
        var provider = new ScriptedProvider().Answer(429, Overloaded, headers).Answer(200, Good);
        using var client = new TestClient(provider, options => options.Retry.BaseDelay = TimeSpan.FromSeconds(10));

        await provider.RunAsync(SendAsync(client));

        Assert.InRange(provider.Times[1], TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15.1));
    }

    [Theory]
    [InlineData(null, 7)]
    [InlineData("Retry-After: 3", 3)]
    public async Task The_wait_in_the_body_counts_when_no_header_tells_one(string? header, double seconds)
    {
        const string Body =
            """{"error":{"code":429,"details":[{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"7s"}]}}""";
        var provider = new ScriptedProvider().Answer(429, Body, header is null ? [] : [header]).Answer(200, Good);
        using var client = new TestClient(provider);

        await provider.RunAsync(SendAsync(client));

        Assert.Equal([TimeSpan.Zero, TimeSpan.FromSeconds(seconds)], provider.Times);
    }

    [Fact]
    public async Task Without_a_wished_wait_each_is_about_twice_the_one_before_and_never_over_the_longest()
    {
        var provider = new ScriptedProvider();
        for (var i = 0; i < 5; i++)
            provider.Answer(529, Overloaded);
        using var client = new TestClient(provider, options =>
        {
            options.Retry.BaseDelay = TimeSpan.FromSeconds(10);
            options.Retry.MaxDelay = TimeSpan.FromSeconds(25);
        });

        var answer = await provider.RunAsync(SendAsync(client));

        Assert.Equal(LlmErrorKind.Overloaded, answer.Error?.Kind);
        double[] waits = [.. provider.Times.Zip(provider.Times.Skip(1), (from, to) => (to - from).TotalSeconds)];
        Assert.Equal(4, waits.Length);
        Assert.InRange(waits[0], 5, 15.1);
        Assert.InRange(waits[1], 10, 25);
        Assert.InRange(waits[2], 20, 25);
        Assert.Equal(25, waits[3]);
    }

    [Theory]
    [InlineData("Retry-After: 61", 61)]
    [InlineData("retry-after-ms: 60001", 60.001)]
    public async Task A_longer_wait_than_the_longest_fails_at_once_and_is_told(string header, double seconds)
    {
        var provider = new ScriptedProvider().Answer(429, Overloaded, header);
        using var client = new TestClient(provider);

        var answer = await SendAsync(client);

        Assert.Equal(TimeSpan.FromSeconds(seconds), answer.Error?.RetryAfter);
        Assert.True(answer.Error?.IsTransient);
    }

    [Theory]
    [InlineData("99999999999999999999")]
    [InlineData("9999999999999999999999999999999999999999")]
    public async Task A_wait_that_no_time_holds_is_no_crash(string value)
    {
        var provider = new ScriptedProvider().Answer(429, Overloaded, $"Retry-After: {value}");
        using var client = new TestClient(provider);

        Assert.Equal(TimeSpan.MaxValue, (await SendAsync(client)).Error?.RetryAfter);
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, false, 2)]
    [InlineData(HttpRequestError.NameResolutionError, false, 2)]
    [InlineData(HttpRequestError.ResponseEnded, false, 1)]
    [InlineData(HttpRequestError.ResponseEnded, true, 2)]
    public async Task A_broken_connection_is_tried_again_when_nothing_was_sent_or_the_caller_agrees(
        HttpRequestError error,
        bool retryLostAnswers,
        int requests
    )
    {
        var provider = new ScriptedProvider().Fail(error).Answer(200, Good);
        using var client = new TestClient(provider, options => options.Retry.RetryLostAnswers = retryLostAnswers);

        var answer = await provider.RunAsync(SendAsync(client));

        Assert.Equal(requests, provider.Sent.Count);
        Assert.Equal(requests == 2 ? null : LlmErrorKind.Connection, answer.Error?.Kind);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task A_silent_provider_is_a_timeout(bool retryLostAnswers, int requests)
    {
        var provider = new ScriptedProvider().FallSilent().Answer(200, Good);
        using var client = new TestClient(provider, options =>
        {
            options.Timeout = TimeSpan.FromSeconds(20);
            options.Retry.RetryLostAnswers = retryLostAnswers;
        });

        var answer = await provider.RunAsync(SendAsync(client));

        Assert.Equal(requests, provider.Sent.Count);
        Assert.True(provider.Clock.Elapsed >= TimeSpan.FromSeconds(20));
        if (!retryLostAnswers)
            Assert.Equal(
                (LlmErrorKind.Timeout, "The provider was silent for longer than 20 seconds."),
                (answer.Error!.Kind, answer.Error.Message)
            );
    }

    [Fact]
    public async Task No_retries_means_one_request()
    {
        var provider = new ScriptedProvider().Answer(529, Overloaded);
        using var client = new TestClient(provider, options => options.Retry.MaxRetries = 0);

        Assert.Equal(LlmErrorKind.Overloaded, (await SendAsync(client)).Error?.Kind);
    }

    [Fact]
    public async Task The_options_are_read_once()
    {
        var provider = new ScriptedProvider().Answer(200, Good);
        TestOptions? kept = null;
        using var client = new TestClient(provider, options => kept = options);
        kept!.BaseUrl = new Uri("https://other.test/");
        kept.ApiKey = "other";
        kept.Headers["late"] = "yes";
        kept.Retry.MaxRetries = -1;

        await SendAsync(client);

        var sent = Assert.Single(provider.Sent);
        Assert.StartsWith("https://api.test/v1/", sent.Url);
        Assert.Equal($"Bearer {TestOptions.Key}", sent.Headers["Authorization"]);
        Assert.False(sent.Headers.ContainsKey("late"));
    }

    [Theory]
    [InlineData(
        """{"error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded"}}}""",
        LlmErrorKind.RateLimited
    )]
    [InlineData("""{"data":[""", LlmErrorKind.InvalidResponse)]
    [InlineData("", LlmErrorKind.InvalidResponse)]
    public async Task A_success_can_hold_an_error_or_nothing_that_can_be_read(string body, LlmErrorKind expected)
    {
        var provider = new ScriptedProvider().Answer(200, body, "x-request-id: req_1");
        using var client = new TestClient(provider, options => options.Retry.MaxRetries = 0);

        var error = (await SendAsync(client)).Error;

        Assert.Equal((expected, "req_1"), (error!.Kind, error.RequestId));
    }

    [Fact]
    public async Task The_page_of_a_proxy_is_no_answer()
    {
        var page = "<html><body>Sign in to the hotel's network</body></html>";
        var provider = new ScriptedProvider().Answer(200, new StringContent(page, Encoding.UTF8, "text/html"));
        using var client = new TestClient(provider);

        var error = (await SendAsync(client)).Error!;

        Assert.Equal((LlmErrorKind.InvalidResponse, page), (error.Kind, error.Body));
    }

    [Fact]
    public async Task White_space_and_a_byte_order_mark_before_the_answer_are_skipped()
    {
        var body = new ByteArrayContent([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("\n\n" + Good)]);
        using var client = new TestClient(new ScriptedProvider().Answer(200, body));

        Assert.True((await SendAsync(client)).IsSuccessful);
    }

    [Theory]
    [InlineData(21, true)]
    [InlineData(20, false)]
    public async Task An_answer_over_the_limit_is_refused(int maxBytes, bool fits)
    {
        Assert.Equal(21, Good.Length);
        using var client = new TestClient(
            new ScriptedProvider().Answer(200, new StreamFixture(Good, 4, "application/json")),
            options => options.MaxResponseBytes = maxBytes
        );

        Assert.Equal(fits ? null : LlmErrorKind.InvalidResponse, (await SendAsync(client)).Error?.Kind);
    }

    [Fact]
    public async Task An_error_whose_body_breaks_off_is_still_that_error()
    {
        var body = new StreamFixture("""{"error":{"mess""", 5, "application/json", StreamFixture.BreakOff);
        using var client = new TestClient(new ScriptedProvider().Answer(404, body));

        var error = (await SendAsync(client)).Error!;

        Assert.Equal((LlmErrorKind.NotFound, 404, """{"error":{"mess"""), (error.Kind, error.StatusCode, error.Body));
    }

    [Fact]
    public async Task Only_the_start_of_a_long_error_is_read()
    {
        var body = new StreamFixture(new string('x', 10_000_000), end: StreamFixture.BreakOff);
        using var client = new TestClient(new ScriptedProvider().Answer(400, body));

        Assert.Equal(64 * 1024, (await SendAsync(client)).Error?.Body?.Length);
        Assert.True(body.IsClosed);
    }

    // Over a real connection, because the part that would follow a redirect or keep a cookie is below the seam of the other tests.
    [Fact]
    public async Task A_redirect_is_not_followed_and_nothing_is_kept_or_packed()
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/v1/count?limit=1" && call.Request.Headers["Cookie"] is null
                ? call.AnswerAsync(307, "", "Location: /elsewhere", "Set-Cookie: a=b; Path=/")
                : call.AnswerAsync(200, Good, "Content-Type: application/json")
        );
        var options = new TestOptions { BaseUrl = new Uri(site.Url + "v1") };
        using var transport = new LlmTransport(TestClient.Provider, options);

        for (var i = 1; i <= 2; i++)
        {
            var error = (await transport.SendAsync(HttpMethod.Post, "count?limit=1", "{}"u8.ToArray(), null, default)).Error!;
            Assert.Equal((LlmErrorKind.InvalidRequest, 307), (error.Kind, error.StatusCode));
            Assert.Equal(i, site.Requests.Count);
        }
        Assert.Null(site.Requests[0].Headers["Accept-Encoding"]);
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown_and_not_reported()
    {
        var provider = new ScriptedProvider().FallSilent().Answer(529, Overloaded);
        using var client = new TestClient(provider);
        using var silent = new CancellationTokenSource();
        using var waiting = new CancellationTokenSource();

        var first = SendAsync(client, cancellationToken: silent.Token);
        await silent.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        var second = SendAsync(client, cancellationToken: waiting.Token);
        await waiting.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(2, provider.Sent.Count);
    }

    [Fact]
    public async Task A_disposed_client_throws()
    {
        var client = new TestClient(new ScriptedProvider());
        client.Dispose();

        var exception = await Assert.ThrowsAsync<ObjectDisposedException>(() => SendAsync(client));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.Chat.CompleteAsync(TestClient.Request(), default));
        Assert.Equal(typeof(TestClient).FullName, exception.ObjectName);
    }

    // While it waits for the head of an answer, for the next try, for the rest of a stream, of an answer and of an error.
    [Theory]
    [InlineData("head")]
    [InlineData("retry")]
    [InlineData("stream")]
    [InlineData("whole")]
    [InlineData("error")]
    public async Task To_dispose_the_client_ends_what_still_runs(string place)
    {
        var provider = new ScriptedProvider();
        _ = place switch
        {
            "head" => provider.FallSilent(),
            "retry" => provider.Answer(529, Overloaded, "Retry-After: 30"),
            "stream" => provider.Answer(200, new StreamFixture("data: {\"text\":\"a\"}\n\n", end: StreamFixture.FallSilent)),
            "whole" => provider.Answer(200, new StreamFixture("{", 1, "application/json", StreamFixture.FallSilent)),
            _ => provider.Answer(400, new StreamFixture("{", 1, "application/json", StreamFixture.FallSilent)),
        };
        var client = new TestClient(provider, options => options.Timeout = Timeout.InfiniteTimeSpan);

        var call = client.Chat.CompleteAsync(TestClient.Request(), default);
        Assert.False(call.IsCompleted);
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Single(provider.Sent);
    }

    public static TheoryData<string, Action<TestOptionsProxy>> WrongOptions() =>
        new()
        {
            { "ApiKey", options => options.Value.ApiKey = "" },
            { "ApiKey", options => options.Value.ApiKey = null! },
            { "ApiKey", options => options.Value.ApiKey = "sk-secret\n" },
            { "ApiKey", options => options.Value.ApiKey = "sk secret" },
            { "ApiKey", options => options.Value.ApiKey = "sk-secrét" },
            { "BaseUrl", options => options.Value.BaseUrl = new Uri("/v1", UriKind.Relative) },
            { "BaseUrl", options => options.Value.BaseUrl = new Uri("file:///v1") },
            { "BaseUrl", options => options.Value.BaseUrl = new Uri("https://api.test/v1?api-version=1") },
            { "BaseUrl", options => options.Value.BaseUrl = new Uri("https://api.test/v1#top") },
            { "Model", options => options.Value.Model = null! },
            { "EmbeddingModel", options => options.Value.EmbeddingModel = null! },
            { "Retry", options => options.Value.Retry = null! },
            { "Headers", options => options.Value.Headers = null! },
            { "x-place", options => options.Value.Headers["x-place"] = "the secr\u00e9t place" },
            { "x-place", options => options.Value.Headers["x-place"] = "secret\r\nx-other: 1" },
            { "x-place", options => options.Value.Headers["x-place"] = null! },
            { "x place", options => options.Value.Headers["x place"] = "here" },
            { "Timeout", options => options.Value.Timeout = TimeSpan.Zero },
            { "Timeout", options => options.Value.Timeout = TimeSpan.FromSeconds(-1) },
            { "Timeout", options => options.Value.Timeout = TimeSpan.FromDays(25) },
            { "MaxResponseBytes", options => options.Value.MaxResponseBytes = 0 },
            { "MaxResponseBytes", options => options.Value.MaxResponseBytes = int.MaxValue + 1L },
            { "Retry", options => options.Value.Retry.MaxRetries = -1 },
            { "Retry", options => options.Value.Retry.BaseDelay = TimeSpan.FromTicks(-1) },
            { "Retry", options => options.Value.Retry.MaxDelay = Timeout.InfiniteTimeSpan },
        };

    [Theory]
    [MemberData(nameof(WrongOptions))]
    public void An_option_that_cannot_work_is_refused_by_its_name(string name, Action<TestOptionsProxy> change)
    {
        var options = new TestOptions();
        change(new TestOptionsProxy(options));

        var exception = Assert.Throws<ArgumentException>(() => new LlmTransport(TestClient.Provider, options));

        Assert.Contains(name, exception.Message);
        Assert.DoesNotContain("secr", exception.ToString());
    }

    [Fact]
    public void The_address_and_the_headers_of_the_provider_are_held_to_the_same_rules()
    {
        var address = TestClient.Provider with { BaseUrl = new Uri("https://api.test/v1?a=b") };
        var header = TestClient.Provider with { Headers = new Dictionary<string, string> { ["test-place"] = "Zürich" } };

        Assert.Contains("BaseUrl", Assert.Throws<ArgumentException>(() => new LlmTransport(address, new TestOptions())).Message);
        Assert.Contains(
            "test-place",
            Assert.Throws<ArgumentException>(() => new LlmTransport(header, new TestOptions())).Message
        );
    }

    public sealed class TestOptionsProxy
    {
        internal TestOptionsProxy(TestOptions value) => Value = value;

        internal TestOptions Value { get; }
    }

    private static Task<LlmResult<JsonElement>> SendAsync(
        TestClient client,
        string body = "{}",
        CancellationToken cancellationToken = default
    ) => client.Transport.SendAsync(HttpMethod.Post, "count?limit=1", Encoding.UTF8.GetBytes(body), "m", cancellationToken);
}

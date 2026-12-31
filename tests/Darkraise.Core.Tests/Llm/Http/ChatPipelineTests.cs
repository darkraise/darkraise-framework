using System.Text;
using Darkraise.Llm;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class ChatPipelineTests
{
    private const string Hello = "data: {\"text\":\"Hel\"}\n\ndata: {\"text\":\"lo\"}\n\ndata: {\"end\":true}\n\n";
    private const string Half = "data: {\"text\":\"Hel\"}\n\n";

    // A23 of the research, behind a first piece.
    private const string Overloaded =
        Half
        + "event: error\ndata: {\"type\": \"error\", \"error\": {\"type\": \"overloaded_error\", \"message\": \"Overloaded\"}}\n\n";

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_stream_gives_its_pieces_and_ends_with_the_one_response(int pieceBytes)
    {
        var provider = new ScriptedProvider().Stream(Hello, pieceBytes, "request-id: req_7", "Set-Cookie: a=b", "x-left: 5");
        using var client = new TestClient(provider);

        var updates = await ReadAsync(client.Chat.StreamAsync(TestClient.Request(new ChatOptions { Seed = 1 }), default));

        Assert.Equal(["Hel", "lo", null], updates.Select(update => update.Text));
        var response = updates[^1].Response!;
        Assert.True(response.IsSuccessful);
        Assert.Equal(("Hello", ChatFinishReason.Stop, "req_7"), (response.Text, response.FinishReason, response.RequestId));
        Assert.Equal(["The test provider has no seed."], response.Warnings);
        Assert.Equal("""{"text":"Hello","end":true}""", response.Raw?.GetRawText());
        Assert.Equal("5", response.Headers["X-Left"]);
        Assert.False(response.Headers.ContainsKey("Set-Cookie"));
        var sent = Assert.Single(provider.Sent);
        Assert.Equal("https://api.test/v1/chat", sent.Url);
        Assert.Equal("""{"model":"test-model","prompt":"Hello?","stream":true}""", sent.Body);
        Assert.Equal("text/event-stream", sent.Headers["Accept"]);
    }

    [Theory]
    [InlineData("{\"text\":\"Hello\"}\r\n{\"end\":true}\n")]
    [InlineData("{\"text\":\"Hello\"}\n{\"end\":true}")]
    public async Task Lines_are_read_as_events_are(string body)
    {
        var provider = new ScriptedProvider().Answer(200, new StreamFixture(body, 3, "application/x-ndjson"));
        using var client = new TestClient(provider);

        var response = await client.With(ChatStreamFormat.JsonLines).CompleteAsync(TestClient.Request(), default);

        Assert.Equal("Hello", response.Text);
        Assert.True(response.IsSuccessful);
        Assert.Equal("application/x-ndjson", provider.Sent[0].Headers["Accept"]);
    }

    [Fact]
    public async Task Extra_members_are_the_last_word_on_the_body()
    {
        var provider = new ScriptedProvider().Stream(Hello);
        using var client = new TestClient(provider);
        var options = new ChatOptions
        {
            ExtraBody = new() { ["prompt"] = null, ["top"] = 5 },
        };

        await client.Chat.CompleteAsync(TestClient.Request(options), default);

        Assert.Equal("""{"model":"test-model","stream":true,"top":5}""", provider.Sent[0].Body);
    }

    [Fact]
    public async Task What_the_provider_cannot_do_is_not_sent()
    {
        var provider = new ScriptedProvider();
        using var client = new TestClient(provider);

        var response = await client.Chat.CompleteAsync(TestClient.Request(new ChatOptions { StopSequences = ["."] }), default);

        Assert.Equal(LlmErrorKind.Unsupported, response.Error?.Kind);
        Assert.Null(response.Message);
        Assert.Empty(provider.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_of_type_json_is_read_whole_whatever_was_asked_for(bool streams)
    {
        var provider = new ScriptedProvider().Answer(200, """{"text":"Hello","end":true}""");
        using var client = new TestClient(provider);

        var updates = await ReadAsync(client.With(streams: streams).StreamAsync(TestClient.Request(), default));

        Assert.Equal(["Hello", null], updates.Select(update => update.Text));
        Assert.True(updates[^1].Response!.IsSuccessful);
        Assert.Equal(streams ? "text/event-stream" : "application/json", provider.Sent[0].Headers["Accept"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    public async Task Another_type_or_none_is_read_as_the_stream_that_was_asked_for(string? mediaType)
    {
        using var client = new TestClient(new ScriptedProvider().Answer(200, new StreamFixture(Hello, 9, mediaType)));

        Assert.Equal("Hello", (await client.Chat.CompleteAsync(TestClient.Request(), default)).Text);
    }

    [Fact]
    public async Task A_web_page_is_no_stream_that_broke_off()
    {
        using var client = new TestClient(new ScriptedProvider().Answer(200, new StreamFixture("<html>", 9, "text/html")));

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.Equal((LlmErrorKind.InvalidResponse, "<html>"), (error.Kind, error.Body));
    }

    // Without an end mark, and with an end inside an event.
    [Theory]
    [InlineData(Half, "Hel")]
    [InlineData("data: {\"text\":\"Hel\"}\n\ndata: {\"te", "Hel")]
    [InlineData("data: {\"text\":\"Hel\"}\n\ndata: [DONE]\n\n", "Hel")]
    [InlineData("", "")]
    public async Task A_stream_without_its_end_mark_is_interrupted_and_keeps_what_arrived(string body, string text)
    {
        using var client = new TestClient(new ScriptedProvider().Stream(body));

        var response = await client.Chat.CompleteAsync(TestClient.Request(), default);

        Assert.Equal((LlmErrorKind.Interrupted, text), (response.Error?.Kind, response.Text));
        Assert.Equal(ChatFinishReason.None, response.FinishReason);
    }

    [Theory]
    [InlineData(false, LlmErrorKind.Interrupted)]
    [InlineData(true, LlmErrorKind.Timeout)]
    public async Task A_stream_that_breaks_or_falls_silent_says_so(bool isSilent, LlmErrorKind expected)
    {
        Func<CancellationToken, ValueTask> end = isSilent ? StreamFixture.FallSilent : StreamFixture.BreakOff;
        var provider = new ScriptedProvider().Answer(200, new StreamFixture(Half, end: end));
        using var client = new TestClient(provider);

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal((expected, "Hel"), (response.Error?.Kind, response.Text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_happens_to_the_connection_after_the_end_mark_does_not_matter(bool isSilent)
    {
        Func<CancellationToken, ValueTask> end = isSilent ? StreamFixture.FallSilent : StreamFixture.BreakOff;
        var provider = new ScriptedProvider().Answer(200, new StreamFixture(Hello, end: end));
        using var client = new TestClient(provider);

        Assert.True((await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default))).IsSuccessful);
    }

    [Fact]
    public async Task The_done_sentinel_ends_the_stream()
    {
        var body = new StreamFixture(Hello + "data: [DONE]\n\ndata: no JSON\n\n", end: StreamFixture.BreakOff);
        using var client = new TestClient(new ScriptedProvider().Answer(200, body));

        Assert.Equal("Hello", (await client.Chat.CompleteAsync(TestClient.Request(), default)).Text);
        Assert.True(body.IsClosed);
    }

    [Fact]
    public async Task Nothing_is_read_after_the_end_mark_of_a_provider_that_sends_nothing_there()
    {
        var body = new StreamFixture(Hello, end: StreamFixture.FallSilent);
        var provider = new ScriptedProvider().Answer(200, body);
        using var client = new TestClient(provider);

        var call = client.With(sendsAfterEnd: false).CompleteAsync(TestClient.Request(), default);

        Assert.Equal("Hello", (await call.WaitAsync(TimeSpan.FromSeconds(30))).Text);
        Assert.Equal(TimeSpan.Zero, provider.Clock.Elapsed);
        Assert.True(body.IsClosed);
    }

    // Each sign of life would begin the time of silence anew.
    [Fact]
    public async Task What_may_follow_the_end_mark_is_awaited_for_a_few_seconds_in_all()
    {
        var provider = new ScriptedProvider();
        var body = new StreamFixture(
            Hello + string.Concat(Enumerable.Repeat(": alive\n\n", 100)),
            10,
            pause: cancellationToken => new ValueTask(Task.Delay(TimeSpan.FromSeconds(1), provider.Clock, cancellationToken))
        );
        using var client = new TestClient(provider.Answer(200, body));

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal("Hello", response.Text);
        Assert.True(response.IsSuccessful);
        Assert.InRange(provider.Clock.Elapsed, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_caller_that_takes_long_with_the_last_piece_still_gets_what_follows_it()
    {
        var provider = new ScriptedProvider().Stream("data: {\"text\":\"a\",\"end\":true}\n\ndata: {\"text\":\"b\"}\n\n");
        using var client = new TestClient(provider);
        var texts = new List<string?>();

        await foreach (var update in client.Chat.StreamAsync(TestClient.Request(), default))
        {
            texts.Add(update.Text);
            if (texts.Count == 1)
                provider.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(["a", "b", null], texts);
    }

    [Theory]
    [InlineData(429, "rate_limit_exceeded", LlmErrorKind.RateLimited, ChatFinishReason.None)]
    [InlineData(400, "content_blocked", LlmErrorKind.Refused, ChatFinishReason.Refusal)]
    public async Task An_error_answer_gives_its_headers_and_a_refusal_its_reason(
        int status,
        string code,
        LlmErrorKind kind,
        ChatFinishReason reason
    )
    {
        var body = $$$"""{"error":{"code":"{{{code}}}","message":"m"}}""";
        var provider = new ScriptedProvider()
            .Answer(529, "", "x-left: 9")
            .Answer(status, body, "x-left: 0", "Set-Cookie: a=b", "x-request-id: req_3");
        using var client = new TestClient(provider, options => options.Retry.MaxRetries = 1);

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal((kind, reason, "req_3"), (response.Error?.Kind, response.FinishReason, response.RequestId));
        Assert.Equal("0", response.Headers["X-Left"]);
        Assert.False(response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task A_lost_connection_has_no_headers_of_the_try_before()
    {
        var provider = new ScriptedProvider().Answer(529, "", "x-left: 9").Fail(HttpRequestError.ResponseEnded);
        using var client = new TestClient(provider);

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal((LlmErrorKind.Connection, 0), (response.Error?.Kind, response.Headers.Count));
    }

    [Theory]
    [InlineData("data: no JSON\n\n")]
    [InlineData("data: {\"text\":\"a\",\"text\":\"b\"}\n\n")]
    [InlineData("data: {\"text\":\"\\ud83d\"}\n\n")]
    [InlineData("data: {\"end\":true}\n\ndata: {\"text\":\"\n\n")]
    public async Task Pieces_that_are_not_what_the_api_says_are_an_invalid_response(string body)
    {
        using var client = new TestClient(new ScriptedProvider().Stream(body));

        Assert.Equal(LlmErrorKind.InvalidResponse, (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error?.Kind);
    }

    [Fact]
    public async Task A_stream_over_the_limit_of_bytes_is_an_invalid_response()
    {
        using var client = new TestClient(new ScriptedProvider().Stream(Hello, 4), options => options.MaxResponseBytes = 40);

        Assert.Equal(LlmErrorKind.InvalidResponse, (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error?.Kind);
    }

    // The default limit of the reader of events is 1 MiB; an event that repeats the whole answer is longer.
    [Fact]
    public async Task A_long_line_is_read()
    {
        var text = new string('x', 3 * 1024 * 1024);
        using var client = new TestClient(
            new ScriptedProvider().Stream($"data: {{\"text\":\"{text}\"}}\n\ndata: {{\"end\":true}}\n\n")
        );

        Assert.Equal(text.Length, (await client.Chat.CompleteAsync(TestClient.Request(), default)).Text.Length);
    }

    [Fact]
    public async Task A_whole_answer_is_asked_for_again_after_an_error_inside_the_stream()
    {
        var provider = new ScriptedProvider().Stream(Overloaded).Stream(Hello);
        using var client = new TestClient(provider);

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal(("Hello", 2), (response.Text, provider.Sent.Count));
        Assert.True(response.IsSuccessful);
    }

    [Fact]
    public async Task Nothing_is_asked_for_again_once_a_piece_was_seen()
    {
        var provider = new ScriptedProvider().Stream(Overloaded, 11, "request-id: req_9");
        using var client = new TestClient(provider);

        var updates = await ReadAsync(client.Chat.StreamAsync(TestClient.Request(), default));

        Assert.Equal(["Hel", null], updates.Select(update => update.Text));
        var response = updates[^1].Response!;
        Assert.Equal(
            (LlmErrorKind.Overloaded, "Overloaded", "req_9"),
            (response.Error!.Kind, response.Error.Message, response.Error.RequestId)
        );
        Assert.Equal("Hel", response.Text);
        Assert.Single(provider.Sent);
    }

    // F-OR-1 under HTTP 200, as OpenRouter sends it.
    [Fact]
    public async Task A_stream_is_asked_for_again_while_nothing_of_it_was_seen()
    {
        var error =
            """{"error":{"code":429,"message":"Rate limit exceeded","metadata":{"error_type":"rate_limit_exceeded","provider_code":"rate_limited"}}}""";
        var provider = new ScriptedProvider().Answer(200, error).Answer(503, "").Stream(Hello);
        using var client = new TestClient(provider);

        var updates = await provider.RunAsync(ReadAsync(client.Chat.StreamAsync(TestClient.Request(), default)));

        Assert.Equal(["Hel", "lo", null], updates.Select(update => update.Text));
        Assert.Equal(3, provider.Sent.Count);
    }

    [Fact]
    public async Task All_attempts_of_a_call_count_together()
    {
        var provider = new ScriptedProvider().Stream(Overloaded).Answer(529, "").Stream(Overloaded);
        using var client = new TestClient(provider, options => options.Retry.MaxRetries = 2);

        var response = await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal((LlmErrorKind.Overloaded, 3), (response.Error?.Kind, provider.Sent.Count));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task A_lost_answer_is_asked_for_again_only_when_the_caller_agrees(bool retryLostAnswers, int requests)
    {
        var provider = new ScriptedProvider().Stream(Half).Stream(Hello);
        using var client = new TestClient(provider, options => options.Retry.RetryLostAnswers = retryLostAnswers);

        await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));

        Assert.Equal(requests, provider.Sent.Count);
    }

    [Fact]
    public async Task Leaving_the_loop_closes_the_response()
    {
        var body = new StreamFixture(Half, end: StreamFixture.FallSilent);
        using var client = new TestClient(new ScriptedProvider().Answer(200, body));

        await foreach (var update in client.Chat.StreamAsync(TestClient.Request(), default))
        {
            Assert.Equal("Hel", update.Text);
            Assert.False(body.IsClosed);
            break;
        }

        Assert.True(body.IsClosed);
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown_out_of_the_loop()
    {
        using var client = new TestClient(new ScriptedProvider().Stream(Hello));
        using var stop = new CancellationTokenSource();
        var seen = new List<ChatUpdate>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.Chat.StreamAsync(TestClient.Request(), default).WithCancellation(stop.Token))
            {
                seen.Add(update);
                await stop.CancelAsync();
            }
        });

        Assert.Equal("Hel", Assert.Single(seen).Text);
    }

    [Fact]
    public async Task A_wrong_request_is_thrown_when_the_loop_begins()
    {
        using var client = new TestClient(new ScriptedProvider());
        var stream = client.Chat.StreamAsync(new ChatRequest { Messages = [] }, default);

        await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(stream));
    }

    private static async Task<List<ChatUpdate>> ReadAsync(IAsyncEnumerable<ChatUpdate> updates)
    {
        var read = new List<ChatUpdate>();
        await foreach (var update in updates)
            read.Add(update);
        return read;
    }
}

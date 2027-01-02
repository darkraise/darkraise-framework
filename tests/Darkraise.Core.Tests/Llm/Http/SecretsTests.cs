using System.Text;
using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class SecretsTests
{
    private const string Key = TestOptions.Key;

    // The key as it is, and as three writers of JSON escape its slash, its plus sign and its letters.
    [Theory]
    [InlineData("sk-test/9f+7Qx==")]
    [InlineData(@"sk-test\/9f+7Qx==")]
    [InlineData(@"sk-test/9f\u002B7Qx\u003D\u003d")]
    [InlineData(@"\u0073k-test/9f+7Qx==")]
    public async Task A_key_that_the_provider_repeats_is_taken_out_of_the_error(string written)
    {
        var body =
            $$$"""{"error":{"type":"authentication_error","code":"bad:{{{written}}}","message":"Incorrect API key provided: {{{written}}}."},"request_id":"{{{written}}}"}""";
        var logger = new RecordingLogger();
        using var client = new TestClient(new ScriptedProvider().Answer(401, body), options => options.Logger = logger);

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.Equal("Incorrect API key provided: [REDACTED].", error.Message);
        Assert.Equal(("bad:[REDACTED]", "[REDACTED]"), (error.Code, error.RequestId));
        Assert.Contains("provided: [REDACTED].", error.Body);
        Assert.DoesNotContain("9f", error.ToString());
        Assert.DoesNotContain("9f", string.Join('\n', logger.Lines));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(15)]
    public async Task A_key_across_the_end_of_what_is_kept_leaves_no_part_of_it(int before)
    {
        var body = new string('x', 64 * 1024 - before) + Key + "tail";
        using var client = new TestClient(new ScriptedProvider().Answer(400, new StringContent(body)));

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.InRange(error.Body!.Length, 64 * 1024 - 15, 64 * 1024);
        Assert.DoesNotContain("sk", error.Body);
    }

    // The body ends inside the key: because the provider sent no more, or because no more of it is read. In the second case the
    // keys before it were replaced by less than they were, so that the end moves into what is kept.
    [Theory]
    [InlineData("the key ", 1, "sk-test/9f+7")]
    [InlineData("the key ", 1, @"sk-test\/9f\u002B7Qx\u003")]
    [InlineData("the key ", 1, @"sk-test\")]
    [InlineData("the keys: ", 6000, "")]
    public async Task A_body_that_ends_inside_the_key_leaves_no_part_of_it(string start, int times, string end)
    {
        var whole = end.Length > 0 ? start : string.Concat(Enumerable.Repeat($"{start}{Key} ", times));
        using var client = new TestClient(new ScriptedProvider().Answer(400, new StringContent(whole + end)));

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.StartsWith(start, error.Body);
        Assert.DoesNotContain("sk-", error.Body);
    }

    [Theory]
    [InlineData("event: error\ndata: {\"error\":{\"message\":\"key " + Key + "\"}}\n\n")]
    [InlineData("data: {\"" + Key + "\":1,\"" + Key + "\":2}\n\n")]
    public async Task Nor_does_an_error_inside_a_stream_hold_it(string stream)
    {
        using var client = new TestClient(new ScriptedProvider().Stream(stream), options => options.Retry.MaxRetries = 0);

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.DoesNotContain("sk-test", error.ToString());
    }

    [Fact]
    public async Task Nor_does_the_error_of_a_connection_that_names_it()
    {
        using var client = new TestClient(new ScriptedProvider().Fail(HttpRequestError.ResponseEnded, $"refused by {Key}"));

        var error = (await client.Chat.CompleteAsync(TestClient.Request(), default)).Error!;

        Assert.Equal("refused by [REDACTED]", error.Message);
    }

    [Fact]
    public async Task The_log_has_a_line_for_each_request_retry_and_failure_and_no_text()
    {
        var logger = new RecordingLogger();
        var provider = new ScriptedProvider()
            .Answer(
                529,
                """{"error":{"type":"overloaded_error","message":"Secret words"}}""",
                "request-id: req_1",
                "Retry-After: 2"
            )
            .Stream("data: {\"text\":\"Secret answer\",\"end\":true}\n\n", int.MaxValue, "request-id: req_2")
            .Answer(400, """{"error":{"message":"Secret words"}}""");
        using var client = new TestClient(provider, options => options.Logger = logger);

        await provider.RunAsync(client.Chat.CompleteAsync(TestClient.Request(), default));
        await client.Chat.CompleteAsync(TestClient.Request(), default);

        Assert.Equal(
            [
                "Warning: test test-model: Overloaded, HTTP 529, request req_1; retry 1 of 4 in 2 s",
                "Debug: test test-model: HTTP 200, request req_2, 2000 ms, 3 tokens in and 13 out",
                "Warning: test test-model: failed after 0 ms: InvalidRequest, HTTP 400",
            ],
            logger.Lines
        );
    }

    [Fact]
    public void The_options_do_not_print_the_key()
    {
        Assert.DoesNotContain(Key, new TestOptions().ToString());
    }

    [Fact]
    public void A_short_key_leaves_the_kind_of_an_error_alone()
    {
        var error = new ErrorReader("e").Read(400, """{"error":{"type":"billing_error","message":"m"}}"""u8);

        Assert.Equal((LlmErrorKind.Billing, "billing_[REDACTED]rror"), (error.Kind, error.Code));
    }
}

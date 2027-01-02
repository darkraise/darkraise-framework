using System.Text;
using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Sessions;
using Darkraise.Tests.Net;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Llm.OpenAiCompatible;

/// <summary>The client against a real server on this machine.</summary>
public sealed class OpenAiCompatibleEndToEndTests
{
    private const string FirstPiece = "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hel\"}}]}\n\n";

    [Fact]
    public async Task A_chat_streams_its_answer()
    {
        await using var site = new HttpSite(call => StreamAsync(call, ConstructedFixtures.F_LCPP_S1));
        using var client = Client(site);
        var text = new StringBuilder();
        ChatResponse? response = null;

        await foreach (var update in client.StreamAsync("Hello?", cancellationToken: TestTimeout.Token))
        {
            text.Append(update.Text);
            response = update.Response;
        }

        Assert.Equal("Hello", text.ToString());
        Assert.Equal(("Hello", "qwen3", 44L), (response?.Text, response?.Model, response?.Usage?.InputTokens));
        var request = Assert.Single(site.Requests);
        Assert.Equal(("POST", "/v1/chat/completions"), (request.Method, request.Target));
        Assert.Equal(
            """{"model":"qwen3","messages":[{"role":"user","content":"Hello?"}],"stream":true,"stream_options":{"include_usage":true}}""",
            request.Text
        );
    }

    [Fact]
    public async Task A_typed_answer_that_misses_a_member_is_corrected()
    {
        await using var site = new HttpSite(call =>
            StreamAsync(
                call,
                TextStream(
                    call.Request.Text.Contains("That is not the JSON", StringComparison.Ordinal)
                        ? """{\"wrong\":\"go\",\"right\":\"goes\",\"note\":null}"""
                        : """{\"wrong\":\"go\"}"""
                )
            )
        );
        using var client = Client(site);

        var response = await client.CompleteAsync(
            "She go to school.",
            SessionJson.Default.Correction,
            cancellationToken: TestTimeout.Token
        );

        Assert.Equal(new Correction("go", "goes", null), response.Value);
        Assert.Equal(2, site.Requests.Count);
        Assert.Contains("\"response_format\":{\"type\":\"json_schema\"", site.Requests[0].Text);
        Assert.Contains("""{"role":"assistant","content":"{\"wrong\":\"go\"}"}""", site.Requests[1].Text);
    }

    [Fact]
    public async Task A_session_runs_the_tool_that_the_model_calls()
    {
        await using var site = new HttpSite(call =>
            StreamAsync(
                call,
                call.Request.Text.Contains("\"role\":\"tool\"", StringComparison.Ordinal)
                    ? TextStream("Seven degrees.")
                    : ConstructedFixtures.F_CHAT_S2
            )
        );
        using var client = Client(site);
        var tool = ChatTool.Create(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            (query, _) => Task.FromResult($"{query.Location}: 7")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [tool] } });

        var response = await session.SendAsync("What is the weather like in Boston today?", TestTimeout.Token);

        Assert.Equal("Seven degrees.", response.Text);
        var messages = JsonText.Member(JsonText.Parse(site.Requests[1].Text), "messages", JsonValueKind.Array)!.Value;
        Assert.True(
            JsonElement.DeepEquals(
                JsonText.Parse(
                    """[{"role":"user","content":"What is the weather like in Boston today?"},{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\"}"}}]},{"role":"tool","tool_call_id":"call_abc123","content":"Boston, MA: 7"}]"""
                ),
                messages
            ),
            messages.ToString()
        );
    }

    [Fact]
    public async Task Leaving_the_loop_closes_the_connection()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            Open(call);
            await SendAsync(call, FirstPiece);
            try
            {
                while (true)
                    await SendAsync(call, ": keep-alive\n\n");
            }
            catch (Exception) when (!call.Stopped.IsCancellationRequested)
            {
                closed.SetResult();
            }
        });
        using var client = Client(site);

        await foreach (var update in client.StreamAsync("Hello?", cancellationToken: TestTimeout.Token))
        {
            Assert.Equal("Hel", update.Text);
            break;
        }

        await closed.Task.WaitAsync(TestTimeout.Token);
    }

    [Fact]
    public async Task Cancelling_ends_a_quiet_stream()
    {
        await using var site = new HttpSite(async call =>
        {
            Open(call);
            await SendAsync(call, FirstPiece);
            await Task.Delay(Timeout.Infinite, call.Stopped);
        });
        using var client = Client(site);
        using var caller = new CancellationTokenSource();
        await using var updates = client.StreamAsync("Hello?", cancellationToken: caller.Token).GetAsyncEnumerator();
        Assert.True(await updates.MoveNextAsync().AsTask().WaitAsync(TestTimeout.Token));
        var next = updates.MoveNextAsync().AsTask();

        await caller.CancelAsync();

        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.WaitAsync(TestTimeout.Token));
        Assert.Equal(caller.Token, stopped.CancellationToken);
    }

    [Fact]
    public async Task A_server_that_ends_each_connection_answers_every_request()
    {
        const string answer =
            """{"choices":[{"index":0,"message":{"role":"assistant","content":"Hello"},"finish_reason":"stop"}]}""";
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            await connection.ReadBodyAsync(head!);
            await connection.SendAsync(
                $"HTTP/1.0 200 OK\r\nContent-Type: application/json\r\nContent-Length: {answer.Length}\r\n\r\n{answer}"
            );
            // The end comes late, when a request that was sent here again is already on its way.
            await connection.ReadRequestHeadAsync();
            connection.Close();
        });
        using var client = new OpenAiCompatibleClient(CompatibleServer.At($"{server.Url}v1"), "", "qwen3");

        for (var round = 0; round < 2; round++)
        {
            var responses = await Task.WhenAll(
                Enumerable.Range(0, 6).Select(_ => client.CompleteAsync("Hello?", cancellationToken: TestTimeout.Token))
            );

            Assert.All(responses, response => Assert.Equal((null, "Hello"), (response.Error, response.Text)));
        }

        Assert.Equal((12, 12), (server.Connections, server.RequestHeads));
    }

    private static OpenAiCompatibleClient Client(HttpSite site) => new(CompatibleServer.At($"{site.Url}v1"), "", "qwen3");

    // The text stands inside a JSON string.
    private static string TextStream(string text) => $$$"""
        data: {"choices":[{"index":0,"delta":{"role":"assistant","content":"{{{text}}}"},"finish_reason":null}]}

        data: {"choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

        data: [DONE]


        """;

    private static async Task StreamAsync(HttpSiteCall call, string body)
    {
        Open(call);
        await SendAsync(call, body);
        call.Response.Close();
    }

    private static void Open(HttpSiteCall call)
    {
        call.Response.ContentType = "text/event-stream";
        call.Response.SendChunked = true;
    }

    private static async Task SendAsync(HttpSiteCall call, string text)
    {
        await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text), call.Stopped);
        await call.Response.OutputStream.FlushAsync(call.Stopped);
    }
}

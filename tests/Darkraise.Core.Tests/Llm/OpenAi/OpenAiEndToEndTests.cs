using System.ComponentModel;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Llm;
using Darkraise.Llm.OpenAi;
using Darkraise.Tests.Net;
using static Darkraise.Tests.Llm.OpenAi.OpenAiComposedFixtures;

namespace Darkraise.Tests.Llm.OpenAi;

public sealed class OpenAiEndToEndTests
{
    private const string Key = "sk-proj-4711";

    [Fact]
    public async Task A_chat_over_a_real_connection()
    {
        await using var site = new HttpSite(call => AnswerAsync(call, OpenAiDocFixtures.F_RESP_S1 + "\n\n"));
        using var client = Connect(site);

        var response = await client.CompleteAsync("Hello!");

        Assert.Equal("Hi there! How can I assist you today?", response.Text);
        Assert.Equal("req_1", response.RequestId);
        var request = Assert.Single(site.Requests);
        Assert.Equal(("POST", "/v1/responses"), (request.Method, request.Target));
        Assert.Equal($"Bearer {Key}", request.Headers["Authorization"]);
        Assert.Equal(("org-1", "proj-1"), (request.Headers["OpenAI-Organization"], request.Headers["OpenAI-Project"]));
        Assert.Contains("\"store\":false", request.Text);
        Assert.DoesNotContain(Key, request.Text);
    }

    [Fact]
    public async Task A_typed_answer()
    {
        await using var site = new HttpSite(call =>
            AnswerAsync(
                call,
                OpenAiSse.Of(Ended("completed", Message("""{\"result\":[{\"wrong\":\"go\",\"right\":\"goes\"}]}""")))
            )
        );
        using var client = Connect(site);

        var response = await client.CompleteAsync("She go to school.", OpenAiTestJson.Default.ListSlip);

        Assert.Equal([new Slip("go", "goes")], response.Value);
        var format = JsonNode.Parse(site.Requests[0].Text)!["text"]!["format"]!;
        Assert.Equal(("json_schema", true), (format["type"]!.GetValue<string>(), format["strict"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task A_round_of_tools()
    {
        var turn = 0;
        await using var site = new HttpSite(call =>
            AnswerAsync(call, ++turn == 1 ? Turn : OpenAiSse.Of(Ended("completed", Message("7 degrees in both."))))
        );
        using var client = Connect(site);
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [WeatherTool()] } });

        var response = await session.SendAsync("What is the weather like in Boston and Paris?");

        Assert.Equal("7 degrees in both.", response.Text);
        var input = JsonNode.Parse(site.Requests[1].Text)!["input"]!.AsArray();
        var said = JsonNode.Parse(TurnResponse)!["output"]!.AsArray();
        Assert.True(JsonNode.DeepEquals(said, new JsonArray([.. input.Skip(1).Take(5).Select(item => item!.DeepClone())])));
        Assert.Equal(
            """[{"type":"function_call_output","call_id":"call_a","output":"7 in Boston, MA"},{"type":"function_call_output","call_id":"call_b","output":"7 in Paris"}]""",
            new JsonArray([.. input.Skip(6).Select(item => item!.DeepClone())]).ToJsonString()
        );
        Assert.Equal(125, session.Usage.InputTokens);
    }

    [Fact]
    public async Task Leaving_the_loop_closes_the_connection()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            call.Response.ContentType = "text/event-stream";
            call.Response.SendChunked = true;
            try
            {
                while (true)
                {
                    await WriteAsync(call, OpenAiSse.Of(TextDelta(0, "more ")));
                    await Task.Delay(5, call.Stopped);
                }
            }
            catch (Exception) when (!call.Stopped.IsCancellationRequested)
            {
                closed.TrySetResult();
            }
        });
        using var client = Connect(site);

        await foreach (var update in client.StreamAsync("Tell a story without an end."))
        {
            Assert.Equal("more ", update.Text);
            break;
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown_out_of_a_silent_stream()
    {
        await using var site = new HttpSite(async call =>
        {
            call.Response.ContentType = "text/event-stream";
            call.Response.SendChunked = true;
            await WriteAsync(call, OpenAiSse.Of(TextDelta(0, "Once")));
            await Task.Delay(Timeout.InfiniteTimeSpan, call.Stopped);
        });
        using var client = Connect(site);
        using var stop = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.StreamAsync("Tell a story.", cancellationToken: stop.Token))
            {
                Assert.Equal("Once", update.Text);
                await stop.CancelAsync();
            }
        });
    }

    internal static ChatTool WeatherTool() =>
        ChatTool.Create(
            "get_current_weather",
            "Get the current weather in a given location",
            OpenAiTestJson.Default.Place,
            (place, _) => Task.FromResult($"7 in {place.Location}")
        );

    private static OpenAiClient Connect(HttpSite site) =>
        new(
            new OpenAiOptions
            {
                ApiKey = Key,
                Model = "gpt-6.2-sol",
                BaseUrl = new Uri(site.Url + "v1"),
                Organization = "org-1",
                Project = "proj-1",
            }
        );

    private static Task AnswerAsync(HttpSiteCall call, string stream) =>
        call.AnswerAsync(200, stream, "Content-Type: text/event-stream; charset=utf-8", "x-request-id: req_1");

    private static async Task WriteAsync(HttpSiteCall call, string text)
    {
        await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text), call.Stopped);
        await call.Response.OutputStream.FlushAsync(call.Stopped);
    }
}

internal sealed record Place([Description("The city and state, e.g. San Francisco, CA")] string Location);

internal sealed record Slip(string Wrong, string Right);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Place))]
[JsonSerializable(typeof(List<Slip>))]
internal sealed partial class OpenAiTestJson : JsonSerializerContext;

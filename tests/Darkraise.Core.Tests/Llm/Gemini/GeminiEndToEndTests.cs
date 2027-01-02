using System.ComponentModel;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Llm;
using Darkraise.Llm.Gemini;
using Darkraise.Tests.Net;
using static Darkraise.Tests.Llm.Gemini.GeminiComposedFixtures;

namespace Darkraise.Tests.Llm.Gemini;

public sealed class GeminiEndToEndTests
{
    private const string Key = "AIzaSy-4711_x";

    [Fact]
    public async Task A_chat_over_a_real_connection()
    {
        await using var site = new HttpSite(call => AnswerAsync(call, GeminiDocFixtures.G10));
        using var client = Connect(site);

        var response = await client.CompleteAsync("Count to 13.");

        Assert.Equal("1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13,", response.Text);
        var request = Assert.Single(site.Requests);
        Assert.Equal(("POST", "/v1/interactions"), (request.Method, request.Target));
        Assert.Equal(Key, request.Headers["x-goog-api-key"]);
        Assert.Equal("text/event-stream", request.Headers["Accept"]);
        Assert.Contains("\"store\":false", request.Text);
        Assert.DoesNotContain(Key, request.Text);
    }

    [Fact]
    public async Task A_typed_answer()
    {
        await using var site = new HttpSite(call =>
            AnswerAsync(call, Saying("""{\"result\":[{\"wrong\":\"go\",\"right\":\"goes\"}]}"""))
        );
        using var client = Connect(site);

        var response = await client.CompleteAsync("She go to school.", GeminiTestJson.Default.ListSlip);

        Assert.Equal([new Slip("go", "goes")], response.Value);
        var format = JsonNode.Parse(site.Requests[0].Text)!["response_format"]!;
        Assert.Equal("application/json", format["mime_type"]!.GetValue<string>());
        Assert.False(format["schema"]!["additionalProperties"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_round_of_tools()
    {
        var turn = 0;
        await using var site = new HttpSite(call => AnswerAsync(call, ++turn == 1 ? Turn : Saying("7 degrees in both.")));
        using var client = Connect(site);
        var weather = ChatTool.Create(
            "get_weather",
            "Get the current weather in a given location",
            GeminiTestJson.Default.Place,
            (place, _) => Task.FromResult($"7 in {place.Location}")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [weather] } });

        var response = await session.SendAsync("What is the weather like in Moscow and Paris?");

        Assert.Equal("7 degrees in both.", response.Text);
        var input = JsonNode.Parse(site.Requests[1].Text)!["input"]!.AsArray();
        var said = JsonNode.Parse(TurnResponse)!["steps"]!.AsArray();
        Assert.True(
            JsonNode.DeepEquals(said, new JsonArray([.. input.Skip(1).Take(said.Count).Select(step => step!.DeepClone())]))
        );
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse(
                    """[{"type":"function_result","call_id":"call_1","name":"get_weather","result":[{"type":"text","text":"7 in Москва"}]},{"type":"function_result","call_id":"call_2","name":"get_weather","result":[{"type":"text","text":"7 in Paris"}]}]"""
                ),
                new JsonArray([.. input.Skip(1 + said.Count).Select(step => step!.DeepClone())])
            )
        );
        Assert.Equal((125, 65), (session.Usage.InputTokens, session.Usage.OutputTokens));
    }

    [Fact]
    public async Task Leaving_the_loop_closes_the_connection()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = new HttpSite(async call =>
        {
            await BeginAsync(call);
            try
            {
                while (true)
                {
                    await WriteAsync(call, GeminiSse.Of(Delta(0, """{"type":"text","text":"more "}""")));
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
            Assert.Equal("Once ", update.Text);
            break;
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown_out_of_a_silent_stream()
    {
        await using var site = new HttpSite(async call =>
        {
            await BeginAsync(call);
            await Task.Delay(Timeout.InfiniteTimeSpan, call.Stopped);
        });
        using var client = Connect(site);
        using var stop = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.StreamAsync("Tell a story.", cancellationToken: stop.Token))
            {
                Assert.Equal("Once ", update.Text);
                await stop.CancelAsync();
            }
        });
    }

    private static GeminiClient Connect(HttpSite site) =>
        new(
            new GeminiOptions
            {
                ApiKey = Key,
                Model = "gemini-helium",
                BaseUrl = new Uri(site.Url + "v1"),
            }
        );

    private static Task AnswerAsync(HttpSiteCall call, string stream) =>
        call.AnswerAsync(200, stream, "Content-Type: text/event-stream; charset=utf-8");

    private static Task BeginAsync(HttpSiteCall call)
    {
        call.Response.ContentType = "text/event-stream";
        call.Response.SendChunked = true;
        return WriteAsync(call, GeminiSse.Of(Start(0, """{"type":"model_output","content":[{"type":"text","text":"Once "}]}""")));
    }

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
internal sealed partial class GeminiTestJson : JsonSerializerContext;

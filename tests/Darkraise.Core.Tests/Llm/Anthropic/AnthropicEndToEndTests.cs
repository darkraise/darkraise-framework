using System.ComponentModel;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Tests.Net;
using static Darkraise.Tests.Llm.Anthropic.AnthropicTest;

namespace Darkraise.Tests.Llm.Anthropic;

internal sealed record City([property: Description("The name")] string Name);

// The fields of A08 and A09.
internal sealed record Contact(string Name, string Email, string PlanInterest, bool DemoRequested);

internal sealed record Place(string Location);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(City))]
[JsonSerializable(typeof(Contact))]
[JsonSerializable(typeof(Place))]
internal sealed partial class AnthropicJson : JsonSerializerContext;

public sealed class AnthropicEndToEndTests
{
    private const string EventStream = "Content-Type: text/event-stream; charset=utf-8";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_text_is_answered()
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(200, AnthropicDocFixtures.A20, EventStream, "request-id: req_1")
        );
        using var client = ClientOf(site);

        var answer = await client.CompleteAsync("Say hello.", cancellationToken: Token);

        Assert.Equal(("Hello!", "req_1"), (answer.Text, answer.RequestId));
        Assert.Equal(("POST", "/v1/messages"), (site.Requests[0].Method, site.Requests[0].Target));
        Assert.Equal($"Bearer {Key}", site.Requests[0].Headers["Authorization"]);
    }

    [Fact]
    public async Task An_answer_becomes_a_type()
    {
        const string Json =
            """{\"name\":\"John Smith\",\"email\":\"john@example.com\",\"plan_interest\":\"Enterprise\",\"demo_requested\":true}""";
        await using var site = new HttpSite(call =>
            call.AnswerAsync(
                200,
                AnthropicDocFixtures
                    .A20.Replace("\"text\": \"Hello\"", $"\"text\": \"{Json}\"", StringComparison.Ordinal)
                    .Replace("\"text\": \"!\"", "\"text\": \"\\n\"", StringComparison.Ordinal),
                EventStream
            )
        );
        using var client = ClientOf(site);

        var answer = await client.CompleteAsync(
            "Extract the key information.",
            AnthropicJson.Default.Contact,
            cancellationToken: Token
        );

        Assert.True(answer.IsSuccessful, answer.Error?.Message);
        Assert.Equal(new Contact("John Smith", "john@example.com", "Enterprise", true), answer.Value);
        AssertJson(
            JsonNode.Parse(AnthropicDocFixtures.A08)!["output_config"]!.ToJsonString(),
            JsonNode.Parse(site.Requests[0].Text)!["output_config"]
        );
    }

    [Fact]
    public async Task A_session_runs_the_tool_and_sends_everything_back()
    {
        var asked = 0;
        await using var site = new HttpSite(call =>
            call.AnswerAsync(
                200,
                Interlocked.Increment(ref asked) == 1 ? AnthropicDocFixtures.A21 : AnthropicDocFixtures.A20,
                EventStream
            )
        );
        using var client = ClientOf(site);
        var tool = ChatTool.Create("get_weather", "Gets the weather.", AnthropicJson.Default.Place, (place, _) =>
            Task.FromResult($"{place.Location}: 15 degrees")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [tool] } });

        var answer = await session.SendAsync("What is the weather like in San Francisco?", Token);

        Assert.True(answer.IsSuccessful, answer.Error?.Message);
        Assert.Equal("Hello!", answer.Text);
        AssertJson(
            """
            [
              {"role":"user","content":[{"type":"text","text":"What is the weather like in San Francisco?"}]},
              {"role":"assistant","content":[
                {"type":"text","text":"Okay,"},
                {"type":"tool_use","id":"toolu_01T1x1fJ34qAmk2tNTrN7Up6","name":"get_weather","input":{"location":"San Francisco, CA"}}
              ]},
              {"role":"user","content":[
                {"type":"tool_result","tool_use_id":"toolu_01T1x1fJ34qAmk2tNTrN7Up6","content":"San Francisco, CA: 15 degrees"}
              ]}
            ]
            """,
            JsonNode.Parse(site.Requests[1].Text)!["messages"]
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Leaving_the_loop_or_cancelling_closes_the_connection(bool cancels)
    {
        var closed = new TaskCompletionSource();
        await using var site = new HttpSite(call => SendForEverAsync(call, closed));
        using var client = ClientOf(site);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var reading = Task.Run(
            async () =>
            {
                await foreach (var update in client.StreamAsync("Say hello.", cancellationToken: stop.Token))
                {
                    Assert.Equal("Hello", update.Text);
                    if (!cancels)
                        break;
                    await stop.CancelAsync();
                }
            },
            Token
        );

        if (cancels)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        else
            await reading;
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
    }

    // Sends the beginning of an answer and then pings, until a write finds that nobody listens any more.
    private static async Task SendForEverAsync(HttpSiteCall call, TaskCompletionSource closed)
    {
        var end = AnthropicDocFixtures.A20.IndexOf("event: content_block_stop", StringComparison.Ordinal);
        var beginning = AnthropicDocFixtures.A20[..end].Replace("\"text\": \"!\"", "\"text\": \"\"", StringComparison.Ordinal);
        call.Response.ContentType = "text/event-stream";
        call.Response.SendChunked = true;
        try
        {
            await WriteAsync(beginning);
            while (true)
            {
                await WriteAsync("event: ping\ndata: {\"type\": \"ping\"}\n\n");
                await Task.Delay(10, call.Stopped);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            closed.TrySetResult();
        }

        async Task WriteAsync(string text)
        {
            await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text), call.Stopped);
            await call.Response.OutputStream.FlushAsync(call.Stopped);
        }
    }

    private static AnthropicClient ClientOf(HttpSite site) =>
        new(
            new AnthropicOptions
            {
                ApiKey = Key,
                Model = Model,
                BaseUrl = new Uri(site.Url + "v1"),
            }
        );
}

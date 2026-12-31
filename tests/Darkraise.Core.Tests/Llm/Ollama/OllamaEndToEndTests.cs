using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Llm;
using Darkraise.Llm.Ollama;
using Darkraise.Tests.Net;
using static Darkraise.Tests.Llm.Ollama.OllamaTest;

namespace Darkraise.Tests.Llm.Ollama;

// The fields of F-OLL-1.
internal sealed record Person(int Age, bool Available);

// The argument of F-OLL-S2.
internal sealed record CityQuery(string City);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(CityQuery))]
internal sealed partial class OllamaJson : JsonSerializerContext;

public sealed class OllamaEndToEndTests
{
    private const string Lines = "Content-Type: application/x-ndjson";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_text_is_answered()
    {
        await using var site = new HttpSite(call => call.AnswerAsync(200, OllamaDocFixtures.F_OLL_S1, Lines));
        using var client = ClientOf(site);

        var answer = await client.CompleteAsync("Say hello.", cancellationToken: Token);

        Assert.Equal((true, "The"), (answer.IsSuccessful, answer.Text));
        Assert.Equal(("POST", "/api/chat"), (site.Requests[0].Method, site.Requests[0].Target));
        Assert.Equal("application/x-ndjson", site.Requests[0].Headers["Accept"]);
        Assert.Null(site.Requests[0].Headers["Authorization"]);
    }

    [Fact]
    public async Task An_answer_becomes_a_type()
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(200, OllamaDocFixtures.F_OLL_1, "Content-Type: application/json; charset=utf-8")
        );
        using var client = ClientOf(site);

        var answer = await client.CompleteAsync(
            "Ollama is 22 years old and busy saving the world.",
            OllamaJson.Default.Person,
            cancellationToken: Token
        );

        Assert.True(answer.IsSuccessful, answer.Error?.Message);
        Assert.Equal(new Person(22, false), answer.Value);
        AssertJson(
            """{"type":"object","properties":{"age":{"type":"integer"},"available":{"type":"boolean"}},"required":["age","available"],"additionalProperties":false}""",
            JsonNode.Parse(site.Requests[0].Text)!["format"]
        );
    }

    [Fact]
    public async Task A_session_runs_the_tool_and_sends_everything_back()
    {
        var asked = 0;
        await using var site = new HttpSite(call =>
            Interlocked.Increment(ref asked) == 1
                ? call.AnswerAsync(200, OllamaDocFixtures.F_OLL_S2, Lines)
                : call.AnswerAsync(200, OllamaDocFixtures.F_OLL_2, "Content-Type: application/json; charset=utf-8")
        );
        using var client = ClientOf(site);
        var tool = ChatTool.Create("get_weather", "Gets the weather.", OllamaJson.Default.CityQuery, (query, _) =>
            Task.FromResult($"{query.City}: 11 degrees celsius")
        );
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [tool] } });

        var answer = await session.SendAsync("what is the weather in Tokyo?", Token);

        Assert.True(answer.IsSuccessful, answer.Error?.Message);
        Assert.Equal("The current temperature in Toronto is 11°C.", answer.Text);
        AssertJson(
            """
            [
              {"role":"user","content":"what is the weather in Tokyo?"},
              {"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_weather","arguments":{"city":"Tokyo"}}}]},
              {"role":"tool","content":"Tokyo: 11 degrees celsius","tool_name":"get_weather"}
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
                    Assert.Equal("The", update.Text);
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

    // Sends one piece of text and then lines without any, until a write finds that nobody listens any more.
    private static async Task SendForEverAsync(HttpSiteCall call, TaskCompletionSource closed)
    {
        var first = OllamaDocFixtures.F_OLL_S1.ReplaceLineEndings("\n").Split('\n')[0];
        call.Response.ContentType = "application/x-ndjson";
        call.Response.SendChunked = true;
        try
        {
            await WriteAsync(first);
            while (true)
            {
                await WriteAsync("""{"model":"llama3.2","message":{"role":"assistant","content":""},"done":false}""");
                await Task.Delay(10, call.Stopped);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            closed.TrySetResult();
        }

        async Task WriteAsync(string line)
        {
            await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), call.Stopped);
            await call.Response.OutputStream.FlushAsync(call.Stopped);
        }
    }

    private static OllamaClient ClientOf(HttpSite site) =>
        new(new OllamaOptions { Model = Model, BaseUrl = new Uri(site.Url + "api") });
}

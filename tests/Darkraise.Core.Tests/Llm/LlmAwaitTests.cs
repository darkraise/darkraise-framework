using System.Net;
using System.Text;
using Darkraise.Llm;
using Darkraise.Llm.Ollama;
using Darkraise.Tests.Llm.Ollama;
using Darkraise.Tests.Net.Http;
using static Darkraise.Tests.InlinePostContext;
using static Darkraise.Tests.Net.Http.ScriptedHandler;

namespace Darkraise.Tests.Llm;

// No await of the folder resumes on the caller's context: a window that blocks on an answer from its own thread would
// otherwise wait for itself. The compiler sees every await; the calls below show that its rule means that.
public sealed class LlmAwaitTests
{
    private const string Json = "application/json";
    private const string JsonLines = "application/x-ndjson";

    [Fact]
    public void The_build_fails_on_an_await_that_names_no_context()
    {
        var lines = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Llm/.editorconfig"));

        Assert.Equal(["[*.cs]", "dotnet_diagnostic.CA2007.severity = error", "dotnet_diagnostic.CS1591.severity = error"], lines);
    }

    [Theory]
    [InlineData("answer")]
    [InlineData("stream")]
    [InlineData("typed answer")]
    [InlineData("turn")]
    [InlineData("streamed turn")]
    [InlineData("vectors")]
    [InlineData("models")]
    public async Task A_call_that_waits_for_the_server_posts_nothing(string kind)
    {
        var released = Gate();
        var (body, mediaType) = kind switch
        {
            "typed answer" => (OllamaDocFixtures.F_OLL_1, Json),
            "vectors" => (OllamaDocFixtures.F_OLL_3, Json),
            "models" => (OllamaDocFixtures.F_OLL_4, Json),
            _ => (OllamaDocFixtures.F_OLL_S1, JsonLines),
        };
        using var client = Client(
            new ScriptedHandler(
                async (_, _) =>
                {
                    await released.Task.ConfigureAwait(false);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = Answer(body, mediaType, Task.CompletedTask) };
                }
            )
        );
        var session = new ChatSession(client);
        string? error = "The call has not ended.";

        var posts = await PostsOfAsync(RunAsync, released.SetResult);

        Assert.Null(error);
        Assert.Equal(0, posts);

        async Task RunAsync() =>
            error = kind switch
            {
                "answer" => (await client.CompleteAsync("Hello!").ConfigureAwait(false)).Error?.Message,
                "stream" => await EndOfAsync(client.StreamAsync("Hello!")).ConfigureAwait(false),
                "typed answer" => (await client.CompleteAsync("Hello!", OllamaJson.Default.Person).ConfigureAwait(false))
                    .Error
                    ?.Message,
                "turn" => (await session.SendAsync("Hello!").ConfigureAwait(false)).Error?.Message,
                "streamed turn" => await EndOfAsync(session.StreamAsync("Hello!")).ConfigureAwait(false),
                "vectors" => (await client.EmbedAsync(["a", "b"]).ConfigureAwait(false)).Error?.Message,
                _ => (await client.ListModelsAsync().ConfigureAwait(false)).Error?.Message,
            };
    }

    // The first await that has to wait is the one that would come back, so each part of a turn gets its turn to be that.
    [Theory]
    [InlineData("piece")]
    [InlineData("error")]
    [InlineData("pause")]
    [InlineData("tool")]
    public async Task A_turn_posts_nothing_whatever_part_of_it_waits(string part)
    {
        var released = Gate();
        var clock = new ManualClock();
        var last = Answer(OllamaDocFixtures.F_OLL_S1, JsonLines, part == "piece" ? released.Task : Task.CompletedTask);
        var handler = part switch
        {
            "error" => new ScriptedHandler(
                Respond(HttpStatusCode.BadRequest, Answer(OllamaDocFixtures.F_OLL_E1, Json, released.Task))
            ),
            "pause" => new ScriptedHandler(Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.OK, last)),
            "tool" => new ScriptedHandler(
                Respond(HttpStatusCode.OK, Answer(OllamaDocFixtures.F_OLL_S2, JsonLines, Task.CompletedTask)),
                Respond(HttpStatusCode.OK, last)
            ),
            _ => new ScriptedHandler(Respond(HttpStatusCode.OK, last)),
        };
        using var client = Client(handler, clock);
        var weather = ChatTool.Create("get_weather", "Gets the weather.", OllamaJson.Default.CityQuery, async (_, _) =>
        {
            await released.Task;
            return "11 degrees";
        });
        var session = new ChatSession(client, new ChatSessionOptions { Chat = new ChatOptions { Tools = [weather] } });
        ChatResponse? response = null;

        var posts = await PostsOfAsync(
            async () => response = await session.SendAsync("Hello!").ConfigureAwait(false),
            () =>
            {
                if (part == "pause")
                    clock.Advance(TimeSpan.FromMinutes(1));
                else
                    released.SetResult();
            }
        );

        Assert.Equal(part == "error" ? "the model failed to generate a response" : null, response!.Error?.Message);
        Assert.Equal(part is "pause" or "tool" ? 2 : 1, handler.Calls);
        Assert.Equal(0, posts);
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static OllamaClient Client(ScriptedHandler handler, TimeProvider? clock = null) =>
        new(new OllamaOptions { Model = OllamaTest.Model, EmbeddingModel = OllamaTest.Model }, clock, handler);

    // A body whose every read waits first.
    private static StreamContent Answer(string body, string mediaType, Task released)
    {
        var content = new StreamContent(new WaitingStream(Encoding.UTF8.GetBytes(body), released));
        content.Headers.TryAddWithoutValidation("Content-Type", mediaType);
        return content;
    }

    private static async Task<string?> EndOfAsync(IAsyncEnumerable<ChatUpdate> updates)
    {
        ChatResponse? response = null;
        await foreach (var update in updates.ConfigureAwait(false))
            response = update.Response;
        return response is null ? "The stream ended without its response." : response.Error?.Message;
    }

    private sealed class WaitingStream(byte[] bytes, Task released) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await released.ConfigureAwait(false);
            return Read(buffer.Span);
        }
    }
}

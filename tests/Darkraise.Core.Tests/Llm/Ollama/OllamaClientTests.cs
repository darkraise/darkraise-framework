using System.Text.Json.Nodes;
using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.Ollama;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Ollama.OllamaTest;

namespace Darkraise.Tests.Llm.Ollama;

public sealed class OllamaClientTests
{
    [Fact]
    public async Task Without_a_key_nothing_of_one_is_sent()
    {
        var server = new ScriptedProvider().Lines(OllamaDocFixtures.F_OLL_S1);
        using var client = Client(server);

        await client.CompleteAsync(Request(null));

        Assert.Equal("http://localhost:11434/api/chat", server.Sent[0].Url);
        Assert.DoesNotContain("Authorization", server.Sent[0].Headers.Select(header => header.Key));
    }

    [Fact]
    public async Task The_key_is_in_its_header_alone()
    {
        var logger = new RecordingLogger();
        var server = new ScriptedProvider()
            .Lines(OllamaDocFixtures.F_OLL_S1)
            .Answer(401, $$"""{"error":"unauthorized: {{Key}}","signin_url":"https://ollama.com/connect?key={{Key}}"}""")
            .Lines($$"""{"error":"no access with {{Key}}"}""");
        using var client = Client(server, options =>
        {
            options.ApiKey = Key;
            options.BaseUrl = new Uri("https://ollama.com/api");
            options.Logger = logger;
            options.Retry.MaxRetries = 0;
        });

        await client.CompleteAsync(Request(null));
        var refused = (await client.CompleteAsync(Request(null))).Error!;
        var inside = (await client.CompleteAsync(Request(null))).Error!;

        var sent = server.Sent[0];
        Assert.Equal("https://ollama.com/api/chat", sent.Url);
        Assert.Equal($"Bearer {Key}", sent.Headers["Authorization"]);
        Assert.DoesNotContain(sent.Headers, header => header.Key != "Authorization" && header.Value.Contains(Key));
        Assert.DoesNotContain(Key, sent.Body!);
        Assert.Equal((LlmErrorKind.Authentication, "unauthorized: [REDACTED]"), (refused.Kind, refused.Message));
        Assert.Equal("no access with [REDACTED]", inside.Message);
        Assert.DoesNotContain(Key, $"{refused}{inside}");
        Assert.DoesNotContain(Key, string.Join('\n', logger.Lines));
    }

    [Fact]
    public void Settings_that_cannot_work_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new OllamaClient((string)null!));
        Assert.Throws<ArgumentException>(() => new OllamaClient(new OllamaOptions { ContextLength = 0 }));
        Assert.Throws<ArgumentException>(() => new OllamaClient(new OllamaOptions { KeepAlive = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentException>(() =>
            new OllamaClient(new OllamaOptions { BaseUrl = new Uri("/api", UriKind.Relative) })
        );
        var error = Assert.Throws<ArgumentException>(() => new OllamaClient(new OllamaOptions { ApiKey = Key + "\n" }));
        Assert.DoesNotContain(Key, error.ToString());
    }

    [Fact]
    public async Task Texts_become_vectors_and_are_never_cut()
    {
        var server = new ScriptedProvider()
            .Answer(200, OllamaDocFixtures.F_OLL_3)
            .Answer(200, """{"embeddings":[[1,2]],"prompt_eval_count":8}""");
        using var client = Client(server, options =>
        {
            options.EmbeddingModel = "all-minilm";
            options.ContextLength = 512;
            options.KeepAlive = Timeout.InfiniteTimeSpan;
        });

        var two = await client.EmbedAsync(["Why is the sky blue?", "Why is the grass green?"]);
        var one = await client.EmbedAsync(["Небо"], new EmbeddingOptions { Model = "bge-m3", Dimensions = 2 });

        Assert.Equal([10, 10], two.Value!.Vectors.Select(vector => vector.Length));
        Assert.Equal((0.010071029f, 0.09072481f), (two.Value.Vectors[0].Span[0], two.Value.Vectors[1].Span[9]));
        Assert.Null(two.Value.Usage);
        Assert.Equal("http://localhost:11434/api/embed", server.Sent[0].Url);
        var expected = JsonNode.Parse(OllamaDocFixtures.F_OLL_3_REQUEST)!;
        expected["truncate"] = false;
        expected["keep_alive"] = -1;
        expected["options"] = new JsonObject { ["num_ctx"] = 512 };
        AssertJson(expected.ToJsonString(), JsonNode.Parse(server.Sent[0].Body!));
        Assert.Equal(new TokenUsage { InputTokens = 8 }, one.Value!.Usage);
        AssertJson(
            """{"model":"bge-m3","input":["Небо"],"truncate":false,"dimensions":2,"keep_alive":-1,"options":{"num_ctx":512}}""",
            JsonNode.Parse(server.Sent[1].Body!)
        );
    }

    [Theory]
    [InlineData(200, "{}", LlmErrorKind.InvalidResponse)]
    [InlineData(200, """{"embeddings":[[1],[2]]}""", LlmErrorKind.InvalidResponse)]
    [InlineData(200, """{"embeddings":["AAAA"]}""", LlmErrorKind.InvalidResponse)]
    [InlineData(413, """{"error":"the input length exceeds the context length"}""", LlmErrorKind.ContextTooLong)]
    [InlineData(400, """{"error":"the input length exceeds the context length"}""", LlmErrorKind.ContextTooLong)]
    public async Task Vectors_that_do_not_fit_the_texts_are_an_error(int status, string body, LlmErrorKind kind)
    {
        using var client = Client(new ScriptedProvider().Answer(status, body), options => options.EmbeddingModel = "bge-m3");

        Assert.Equal(kind, (await client.EmbedAsync(["a"])).Error?.Kind);
    }

    [Fact]
    public async Task What_the_texts_are_for_is_refused_before_anything_is_sent()
    {
        var provider = new ScriptedProvider();
        using var client = Client(provider, options => options.EmbeddingModel = "bge-m3");

        var error = (await client.EmbedAsync(["a"], new EmbeddingOptions { Input = EmbeddingInput.Query })).Error;

        Assert.Equal(LlmErrorKind.Unsupported, error?.Kind);
        Assert.Contains("Input", error!.Message);
        Assert.Empty(provider.Sent);
    }

    [Fact]
    public async Task The_models_of_the_server_are_listed()
    {
        var server = new ScriptedProvider()
            .Answer(200, OllamaDocFixtures.F_OLL_4)
            .Answer(
                200,
                """{"models":[{"name":"qwen3:latest","model":"qwen3:latest","capabilities":["completion","tools"],"details":{"context_length":40960}},{"name":"old"},{"model":7},7]}"""
            )
            .Answer(200, "{}");
        using var client = Client(server);

        var first = Assert.Single((await client.ListModelsAsync()).Value!);
        var newer = (await client.ListModelsAsync()).Value!;
        var none = (await client.ListModelsAsync()).Value!;

        Assert.Equal("http://localhost:11434/api/tags", server.Sent[0].Url);
        Assert.Equal(
            ("llama3.2:latest", "llama3.2:latest", null, null),
            (first.Id, first.DisplayName, first.ContextLength, first.MaxOutputTokens)
        );
        Assert.Equal(2019393189, JsonText.Long(first.Raw, "size"));
        Assert.Equal([("qwen3:latest", 40960L), ("old", null)], newer.Select(model => (model.Id, model.ContextLength)));
        Assert.Empty(none);
    }

    [Fact]
    public async Task A_registered_client_is_all_that_it_can_do()
    {
        var container = new ServiceContainer();
        container
            .AddOllama(options => options.Model = "a")
            .AddOllama(options => (options.Model, options.ContextLength) = ("b", 16384), key: "local");

        var client = container.GetRequiredService<IChatClient>();

        Assert.Equal(("ollama", "a"), (client.Provider, client.Model));
        Assert.Same(client, container.GetRequiredService<IEmbeddingClient>());
        Assert.Same(client, container.GetRequiredService<IModelCatalog>());
        Assert.Same(client, container.GetRequiredService<OllamaClient>());
        Assert.Equal("b", container.GetRequiredKeyedService<IChatClient>("local").Model);
        container.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CompleteAsync(Request(null)));
    }
}

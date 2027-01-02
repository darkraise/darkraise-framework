using System.Text.Json.Nodes;
using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.Gemini;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.Gemini;

public sealed class GeminiClientTests
{
    private const string Key = "AIzaSy-4711_x";

    [Fact]
    public async Task The_key_is_in_its_header_and_in_no_error()
    {
        var provider = new ScriptedProvider()
            .Answer(400, GeminiDocFixtures.G18)
            .Answer(400, GeminiDocFixtures.G19)
            .Answer(403, $$$"""{"error":{"code":"permission_denied","message":"The key {{{Key}}} may not do this."}}""");
        var logger = new RecordingLogger();
        using var client = Connect(provider, options => options.Logger = logger);

        var wrong = (await client.CompleteAsync("Hello")).Error!;
        var key = (await client.CompleteAsync("Hello")).Error!;
        var denied = (await client.CompleteAsync("Hello")).Error!;

        Assert.Equal((LlmErrorKind.InvalidRequest, "invalid_request"), (wrong.Kind, wrong.Code));
        Assert.Equal((LlmErrorKind.Authentication, "API_KEY_INVALID"), (key.Kind, key.Code));
        Assert.Equal(LlmErrorKind.PermissionDenied, denied.Kind);
        Assert.Equal("The key [REDACTED] may not do this.", denied.Message);
        Assert.DoesNotContain(Key, denied.ToString() + string.Join('\n', logger.Lines));
        Assert.All(provider.Sent, sent =>
        {
            Assert.Equal("https://generativelanguage.googleapis.com/v1/interactions", sent.Url);
            Assert.Equal(Key, sent.Headers["x-goog-api-key"]);
            Assert.False(sent.Headers.ContainsKey("Authorization"));
            Assert.DoesNotContain(Key, sent.Body);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("AIza Sy")]
    [InlineData("AIza-\n")]
    public void A_key_that_cannot_be_one_is_refused_and_not_repeated(string key)
    {
        var refused = Assert.Throws<ArgumentException>(() => new GeminiClient(key, "gemini-helium"));

        if (key.Length > 0)
            Assert.DoesNotContain(key, refused.Message);
    }

    [Fact]
    public async Task A_failure_that_the_stream_tells_of_is_tried_again()
    {
        var provider = new ScriptedProvider()
            .Stream(GeminiSse.Of(GeminiDocFixtures.G12.Split('\n')[^1]))
            .Stream(
                GeminiSse.Of(
                    """{"event_type":"interaction.completed","interaction":{"status":"failed","errors":[{"code":"service_unavailable","message":"m"}]}}"""
                )
            )
            .Stream(GeminiComposedFixtures.Saying("Hello"));
        using var client = Connect(provider);

        var response = await provider.RunAsync(client.CompleteAsync("Hello"));

        Assert.Equal("Hello", response.Text);
        Assert.Equal(3, provider.Sent.Count);
    }

    [Fact]
    public async Task Each_text_is_embedded_by_a_request_of_its_own()
    {
        var provider = new ScriptedProvider()
            .Answer(200, GeminiComposedFixtures.G23)
            .Answer(200, """{"embeddings":[{"values":[1,2]}]}""");
        using var client = Connect(provider);
        string[] texts = ["task: search result | query: What is the meaning of life?", "title: none | text: An answer."];

        var vectors = await client.EmbedAsync(texts);
        var one = await client.EmbedAsync(["Hello"], new() { Model = "models/gemini-embedding-001", Dimensions = 2 });

        Assert.Equal(
            [
                [0.0123f, -0.0456f],
                [0.0789f, 0.0012f],
            ],
            vectors.Value!.Vectors.Select(vector => vector.ToArray())
        );
        Assert.Equal(21, vectors.Value.Usage?.InputTokens);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1/models/gemini-embedding-2:batchEmbedContents",
            provider.Sent[0].Url
        );
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(GeminiComposedFixtures.G23_Request), JsonNode.Parse(provider.Sent[0].Body!))
        );
        Assert.Null(one.Value!.Usage);
        Assert.EndsWith("/v1/models/gemini-embedding-001:batchEmbedContents", provider.Sent[1].Url);
        Assert.Equal(
            """{"requests":[{"model":"models/gemini-embedding-001","content":{"parts":[{"text":"Hello"}]},"output_dimensionality":2}]}""",
            provider.Sent[1].Body
        );
    }

    [Theory]
    [InlineData("""{"embeddings":[{"values":[1]},{"values":[2]}]}""")]
    [InlineData("""{"embeddings":[{}]}""")]
    [InlineData("""{"embeddings":[7]}""")]
    [InlineData("""{"embedding":{"values":[1]}}""")]
    public async Task Vectors_that_do_not_fit_the_texts_are_an_invalid_response(string body)
    {
        using var client = Connect(new ScriptedProvider().Answer(200, body));

        Assert.Equal(LlmErrorKind.InvalidResponse, (await client.EmbedAsync(["Hello"])).Error?.Kind);
    }

    [Fact]
    public async Task Models_are_listed_over_all_pages_by_the_id_that_a_chat_takes()
    {
        var provider = new ScriptedProvider()
            .Answer(200, GeminiComposedFixtures.G22)
            .Answer(200, """{"models":[{"name":"models/gemini-helium"},{"displayName":"nameless"},{"name":"models/"}]}""");
        using var client = Connect(provider);

        var models = (await client.ListModelsAsync()).Value!;

        Assert.Equal(["gemini-3.8-flash", "gemini-helium"], models.Select(model => model.Id));
        Assert.Equal(
            ("Gemini 3.8 Flash", 1_048_576L, 65_536L),
            (models[0].DisplayName, models[0].ContextLength, models[0].MaxOutputTokens)
        );
        Assert.Equal("001", JsonText.String(models[0].Raw, "version"));
        Assert.Equal(
            [
                "https://generativelanguage.googleapis.com/v1/models?pageSize=1000",
                "https://generativelanguage.googleapis.com/v1/models?pageSize=1000&pageToken=abc",
            ],
            provider.Sent.Select(sent => sent.Url)
        );
    }

    [Fact]
    public void One_client_is_registered_as_everything_it_can_do()
    {
        using var container = new ServiceContainer();
        container.AddGemini(options => (options.ApiKey, options.Model) = (Key, "gemini-helium"));
        container.AddGemini(options => (options.ApiKey, options.Model) = (Key, "gemini-3.8-flash"), "small");

        var client = container.GetRequiredService<GeminiClient>();

        Assert.Equal(("gemini", "gemini-helium"), (client.Provider, client.Model));
        Assert.Same(client, container.GetRequiredService<IChatClient>());
        Assert.Same(client, container.GetRequiredService<IEmbeddingClient>());
        Assert.Same(client, container.GetRequiredService<IModelCatalog>());
        Assert.Null(container.GetService<ITokenCounter>());
        Assert.Equal("gemini-3.8-flash", container.GetRequiredKeyedService<IChatClient>("small").Model);
    }

    [Fact]
    public async Task What_the_texts_are_for_is_refused_before_anything_is_sent()
    {
        var provider = new ScriptedProvider();
        using var client = Connect(provider);

        var error = (await client.EmbedAsync(["a"], new EmbeddingOptions { Input = EmbeddingInput.Query })).Error;

        Assert.Equal(LlmErrorKind.Unsupported, error?.Kind);
        Assert.Contains("Input", error!.Message);
        Assert.Empty(provider.Sent);
    }

    [Fact]
    public async Task A_disposed_client_throws()
    {
        var client = Connect(new ScriptedProvider());
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CompleteAsync("Hello"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.EmbedAsync(["Hello"]));
    }

    private static GeminiClient Connect(ScriptedProvider provider, Action<GeminiOptions>? configure = null)
    {
        var options = new GeminiOptions
        {
            ApiKey = Key,
            Model = "gemini-helium",
            EmbeddingModel = "gemini-embedding-2",
        };
        configure?.Invoke(options);
        return new GeminiClient(options, provider.Clock, provider);
    }
}

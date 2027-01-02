using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.OpenAi;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.OpenAi;

public sealed class OpenAiClientTests
{
    private const string Key = "sk-proj-4711";

    [Fact]
    public async Task The_key_is_in_its_header_and_in_no_error()
    {
        var provider = new ScriptedProvider()
            .Answer(400, OpenAiComposedFixtures.F_ERR_1, "x-request-id: req_9")
            .Answer(
                401,
                $$$"""{"error":{"message":"Incorrect API key provided: {{{Key}}}.","type":"invalid_request_error","param":null,"code":"invalid_api_key"}}"""
            );
        var logger = new RecordingLogger();
        using var client = Connect(provider, options => options.Logger = logger);

        var schema = (await client.CompleteAsync("Hello")).Error!;
        var key = (await client.CompleteAsync("Hello")).Error!;

        Assert.Equal((LlmErrorKind.InvalidRequest, "invalid_json_schema"), (schema.Kind, schema.Code));
        Assert.Equal((400, "req_9"), (schema.StatusCode, schema.RequestId));
        Assert.Equal((LlmErrorKind.Authentication, "invalid_api_key"), (key.Kind, key.Code));
        Assert.Equal("Incorrect API key provided: [REDACTED].", key.Message);
        Assert.DoesNotContain(Key, key.ToString() + string.Join('\n', logger.Lines));
        Assert.Equal("https://api.openai.com/v1/responses", provider.Sent[0].Url);
        Assert.Equal($"Bearer {Key}", provider.Sent[0].Headers["Authorization"]);
        Assert.False(provider.Sent[0].Headers.ContainsKey("OpenAI-Organization"));
        Assert.False(provider.Sent[0].Headers.ContainsKey("OpenAI-Project"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("sk proj")]
    [InlineData("sk-\n")]
    public void A_key_that_cannot_be_one_is_refused_and_not_repeated(string key)
    {
        var refused = Assert.Throws<ArgumentException>(() => new OpenAiClient(key, "gpt-6.2-sol"));

        if (key.Length > 0)
            Assert.DoesNotContain(key, refused.Message);
    }

    [Fact]
    public async Task A_failure_that_the_stream_tells_of_is_tried_again()
    {
        var provider = new ScriptedProvider()
            .Stream(OpenAiSse.Of(OpenAiDocFixtures.F_RESP_S4.Split('\n')[0]))
            .Stream(OpenAiSse.Of(OpenAiComposedFixtures.Ended("completed", OpenAiComposedFixtures.Message("Hello"))));
        using var client = Connect(provider);

        var response = await provider.RunAsync(client.CompleteAsync("Hello"));

        Assert.Equal("Hello", response.Text);
        Assert.Equal(2, provider.Sent.Count);
    }

    [Fact]
    public async Task Tokens_are_counted_over_what_makes_up_the_prompt()
    {
        var provider = new ScriptedProvider().Answer(200, """{"object":"response.input_tokens","input_tokens":11}""");
        using var client = Connect(provider);
        var options = new ChatOptions
        {
            System = "Be brief.",
            MaxOutputTokens = 50,
            Temperature = 0.5,
            Reasoning = ReasoningEffort.Low,
            ToolChoice = ChatToolChoice.Auto,
            PromptCache = PromptCache.Extended,
            ExtraBody = new()
            {
                ["service_tier"] = "flex",
                ["instructions"] = null,
                ["reasoning"] = new System.Text.Json.Nodes.JsonObject { ["mode"] = "pro" },
            },
        };

        var count = await client.CountTokensAsync(new() { Messages = [ChatMessage.User("Hello")], Options = options });

        Assert.Equal(11, count.Value);
        Assert.Equal("https://api.openai.com/v1/responses/input_tokens", provider.Sent[0].Url);
        Assert.Equal(
            """{"model":"gpt-6.2-sol","input":[{"role":"user","content":[{"type":"input_text","text":"Hello"}]}],"reasoning":{"effort":"low","mode":"pro"}}""",
            provider.Sent[0].Body
        );
        Assert.Equal(3, options.ExtraBody.Count);
    }

    [Fact]
    public async Task Counting_fails_as_a_chat_does()
    {
        var provider = new ScriptedProvider().Answer(200, """{"object":"response"}""").Answer(404, "");
        using var client = Connect(provider);
        ChatRequest hello = new() { Messages = [ChatMessage.User("Hello")] };
        ChatRequest stopped = new()
        {
            Messages = hello.Messages,
            Options = new() { StopSequences = ["."] },
        };

        Assert.Equal(LlmErrorKind.InvalidResponse, (await client.CountTokensAsync(hello)).Error?.Kind);
        Assert.Equal(LlmErrorKind.NotFound, (await client.CountTokensAsync(hello)).Error?.Kind);
        Assert.Equal(LlmErrorKind.Unsupported, (await client.CountTokensAsync(stopped)).Error?.Kind);
        await Assert.ThrowsAsync<ArgumentException>(() => client.CountTokensAsync(new() { Messages = [] }));
        Assert.Equal(2, provider.Sent.Count);
    }

    // F-EMB-1 of the research, from OpenAI's documentation.
    [Fact]
    public async Task Texts_are_embedded_and_models_listed()
    {
        var provider = new ScriptedProvider()
            .Answer(
                200,
                """{"object":"list","data":[{"object":"embedding","embedding":[0.26726124,0.53452248,0.80178373],"index":0}],"model":"text-embedding-3-small","usage":{"prompt_tokens":2,"total_tokens":2}}"""
            )
            .Answer(200, """{"object":"list","data":[{"id":"gpt-6.3-astra","object":"model"}]}""");
        using var client = Connect(provider, options => options.EmbeddingModel = "text-embedding-3-small");

        var vectors = await client.EmbedAsync(["Hello world"], new EmbeddingOptions { Dimensions = 3 });
        var models = await client.ListModelsAsync();

        Assert.Equal(3, Assert.Single(vectors.Value!.Vectors).Length);
        Assert.Equal("""{"model":"text-embedding-3-small","input":["Hello world"],"dimensions":3}""", provider.Sent[0].Body);
        Assert.Equal("gpt-6.3-astra", Assert.Single(models.Value!).Id);
        Assert.Equal("https://api.openai.com/v1/models", provider.Sent[1].Url);
    }

    [Fact]
    public void One_client_is_registered_as_everything_it_can_do()
    {
        using var container = new ServiceContainer();
        container.AddOpenAi(options => (options.ApiKey, options.Model) = (Key, "gpt-6.2-sol"));
        container.AddOpenAi(options => (options.ApiKey, options.Model) = (Key, "gpt-6-luna"), "small");

        var client = container.GetRequiredService<OpenAiClient>();

        Assert.Equal(("openai", "gpt-6.2-sol"), (client.Provider, client.Model));
        Assert.Same(client, container.GetRequiredService<IChatClient>());
        Assert.Same(client, container.GetRequiredService<IEmbeddingClient>());
        Assert.Same(client, container.GetRequiredService<ITokenCounter>());
        Assert.Same(client, container.GetRequiredService<IModelCatalog>());
        Assert.Equal("gpt-6-luna", container.GetRequiredKeyedService<IChatClient>("small").Model);
    }

    [Fact]
    public async Task What_the_texts_are_for_is_refused_before_anything_is_sent()
    {
        var provider = new ScriptedProvider();
        using var client = Connect(provider, options => options.EmbeddingModel = "text-embedding-3-small");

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
    }

    private static OpenAiClient Connect(ScriptedProvider provider, Action<OpenAiOptions>? configure = null)
    {
        var options = new OpenAiOptions { ApiKey = Key, Model = "gpt-6.2-sol" };
        configure?.Invoke(options);
        return new OpenAiClient(options, provider.Clock, provider);
    }
}

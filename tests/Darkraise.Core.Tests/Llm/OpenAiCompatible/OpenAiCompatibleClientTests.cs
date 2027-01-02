using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.OpenAiCompatible;

public sealed class OpenAiCompatibleClientTests
{
    private const string Key = "sk-or-v1/9f+7Qx==";
    private const string Answer = """{"choices":[{"message":{"content":"Hi"},"finish_reason":"stop"}]}""";

    [Fact]
    public void Each_profile_has_the_address_of_the_documentation_and_a_name_of_its_own()
    {
        CompatibleServer[] servers =
        [
            CompatibleServer.OpenAi,
            CompatibleServer.OpenRouter,
            CompatibleServer.DeepSeek,
            CompatibleServer.Groq,
            CompatibleServer.Mistral,
            CompatibleServer.Vllm,
            CompatibleServer.LmStudio,
            CompatibleServer.LlamaCpp,
            CompatibleServer.At("http://LocalHost:11434/v1"),
        ];

        Assert.Equal(
            [
                "openai https://api.openai.com/v1",
                "openrouter https://openrouter.ai/api/v1",
                "deepseek https://api.deepseek.com/",
                "groq https://api.groq.com/openai/v1",
                "mistral https://api.mistral.ai/v1",
                "vllm http://localhost:8000/v1",
                "lmstudio http://localhost:1234/v1",
                "llamacpp http://localhost:9931/v1",
                "localhost:11434 http://localhost:11434/v1",
            ],
            servers.Select(server => $"{server.Name} {server.BaseUrl}")
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost:1234/v1")]
    [InlineData("/v1")]
    [InlineData("ftp://localhost/v1")]
    [InlineData("http://gpu:8080/v1?api-version=1")]
    [InlineData("http://gpu:8080/v1#a")]
    public void An_address_that_is_none_is_refused_at_once(string address)
    {
        Assert.ThrowsAny<ArgumentException>(() => CompatibleServer.At(address));
        Assert.ThrowsAny<ArgumentException>(() =>
            CompatibleServer.OpenAi with
            {
                BaseUrl = new Uri(address, UriKind.RelativeOrAbsolute),
            }
        );
    }

    [Fact]
    public void A_key_that_cannot_be_one_is_refused_and_not_shown()
    {
        var refusal = Assert.Throws<ArgumentException>(() =>
            new OpenAiCompatibleClient(CompatibleServer.OpenAi, Key + "\n", "m")
        );

        Assert.DoesNotContain("sk-or", refusal.ToString());
    }

    [Fact]
    public async Task The_key_is_in_the_header_and_in_nothing_that_comes_back()
    {
        var logger = new RecordingLogger();
        var provider = new ScriptedProvider()
            .Answer(200, Answer)
            .Answer(401, $$$"""{"error":{"message":"No key {{{Key}}}","code":"{{{Key}}}"}}""")
            .Stream($$$"""data: {"choices":[{"error":{"message":"No key {{{Key}}}"},"delta":{}}]}""" + "\n\n");
        using var client = Create(provider, CompatibleServer.OpenRouter, options =>
        {
            options.ApiKey = Key;
            options.Logger = logger;
            options.Retry.MaxRetries = 0;
        });

        Assert.Equal("Hi", (await client.CompleteAsync("Hello?")).Text);
        string[] errors =
        [
            (await client.CompleteAsync("Hello?")).Error!.ToString(),
            (await client.CompleteAsync("Hello?")).Error!.ToString(),
        ];

        Assert.All(provider.Sent, sent => Assert.Equal($"Bearer {Key}", sent.Headers["Authorization"]));
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", provider.Sent[0].Url);
        Assert.All(errors, error => Assert.Contains("No key [REDACTED]", error));
        Assert.DoesNotContain("9f", string.Join('\n', [.. errors, .. logger.Lines]));
    }

    [Fact]
    public async Task Without_a_key_there_is_no_header_and_another_address_takes_the_place_of_the_servers()
    {
        var provider = new ScriptedProvider().Answer(200, Answer);
        using var client = Create(provider, CompatibleServer.LlamaCpp, options =>
            options.BaseUrl = new Uri("http://gpu:8080/v1/")
        );

        await client.CompleteAsync("Hello?");

        Assert.False(provider.Sent[0].Headers.ContainsKey("Authorization"));
        Assert.Equal("http://gpu:8080/v1/chat/completions", provider.Sent[0].Url);
        Assert.Equal(("llamacpp", "m"), (client.Provider, client.Model));
    }

    [Fact]
    public async Task Groq_is_not_asked_for_a_stream_when_it_has_to_keep_to_a_schema()
    {
        var provider = new ScriptedProvider().Answer(200, TrimmedFixtures.F_GROQ_2).Stream(OfficialFixtures.F_CHAT_S1);
        using var client = Create(provider, CompatibleServer.Groq);
        var format = new ChatOutputFormat("a", new() { ["type"] = "object" });

        await client.CompleteAsync("Hello?", new ChatOptions { OutputFormat = format });
        await client.CompleteAsync("Hello?");

        Assert.DoesNotContain("\"stream\"", provider.Sent[0].Body);
        Assert.Equal("application/json", provider.Sent[0].Headers["Accept"]);
        Assert.Contains("\"stream\":true", provider.Sent[1].Body);
    }

    [Fact]
    public async Task Vectors_and_models_come_from_the_same_server()
    {
        var provider = new ScriptedProvider().Answer(200, OfficialFixtures.F_EMB_1).Answer(200, OfficialFixtures.F_MOD_1);
        using var client = Create(provider, CompatibleServer.Mistral, options => options.EmbeddingModel = "mistral-embed");

        var vectors = await client.EmbedAsync(["Hello world"], new EmbeddingOptions { Dimensions = 3 });
        var models = await client.ListModelsAsync();

        Assert.Equal([0.26726124f, 0.53452248f, 0.80178373f], Assert.Single(vectors.Value!.Vectors).ToArray());
        Assert.Equal("""{"model":"mistral-embed","input":["Hello world"],"output_dimension":3}""", provider.Sent[0].Body);
        Assert.Equal(["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6-luna"], models.Value!.Select(model => model.Id));
        Assert.Equal("https://api.mistral.ai/v1/models", provider.Sent[1].Url);
    }

    [Fact]
    public async Task What_the_texts_are_for_is_refused_before_anything_is_sent()
    {
        var provider = new ScriptedProvider();
        using var client = Create(provider, CompatibleServer.Groq);

        var error = (await client.EmbedAsync(["a"], new EmbeddingOptions { Model = "m", Input = EmbeddingInput.Query })).Error;

        Assert.Equal(LlmErrorKind.Unsupported, error?.Kind);
        Assert.Contains("Input", error!.Message);
        Assert.Empty(provider.Sent);
    }

    [Fact]
    public async Task The_container_gives_one_client_for_all_that_it_can_do()
    {
        var container = new ServiceContainer();
        container.AddOpenAiCompatible(
            options =>
            {
                options.Server = CompatibleServer.LmStudio;
                options.Model = "m";
            },
            key: "local"
        );

        var client = container.GetRequiredKeyedService<OpenAiCompatibleClient>("local");

        Assert.Equal(("lmstudio", "m"), (client.Provider, client.Model));
        Assert.Same(client, container.GetRequiredKeyedService<IChatClient>("local"));
        Assert.Same(client, container.GetRequiredKeyedService<IEmbeddingClient>("local"));
        Assert.Same(client, container.GetRequiredKeyedService<IModelCatalog>("local"));
        container.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CompleteAsync("Hello?"));
    }

    private static OpenAiCompatibleClient Create(
        ScriptedProvider provider,
        CompatibleServer server,
        Action<OpenAiCompatibleOptions>? configure = null
    )
    {
        var options = new OpenAiCompatibleOptions { Server = server, Model = "m" };
        configure?.Invoke(options);
        return new OpenAiCompatibleClient(options, provider.Clock, provider);
    }
}

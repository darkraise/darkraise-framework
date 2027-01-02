using Darkraise.Llm;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Http;

public sealed class OpenAiEndpointsTests
{
    // F-EMB-1 and F-MOD-1 of the research, both from OpenAI's documentation.
    private const string Embedding =
        """{"object":"list","data":[{"object":"embedding","embedding":[0.26726124,0.53452248,0.80178373],"index":0}],"model":"text-embedding-3-small","usage":{"prompt_tokens":2,"total_tokens":2}}""";
    private const string Models =
        """{"object":"list","first_id":"gpt-6.3-astra","last_id":"gpt-6-luna","has_more":false,"data":[{"id":"gpt-6.3-astra","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6.2-sol","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null},{"id":"gpt-6-luna","object":"model","created":1686935002,"owned_by":"openai","shutdown_date":null}]}""";

    [Fact]
    public async Task A_text_becomes_a_vector()
    {
        var provider = new ScriptedProvider().Answer(200, Embedding);
        using var client = new TestClient(provider);

        var result = await EmbedAsync(client, ["Hello world"], new EmbeddingOptions { Dimensions = 3 });

        Assert.True(result.IsSuccessful);
        Assert.Equal([0.26726124f, 0.53452248f, 0.80178373f], Assert.Single(result.Value.Vectors).ToArray());
        Assert.Equal(new TokenUsage { InputTokens = 2 }, result.Value.Usage);
        var sent = Assert.Single(provider.Sent);
        Assert.Equal("https://api.test/v1/embeddings", sent.Url);
        Assert.Equal("""{"model":"text-embedding-3-small","input":["Hello world"],"size":3}""", sent.Body);
    }

    [Theory]
    [InlineData("""{"data":[{"index":1,"embedding":[2]},{"index":0,"embedding":[1]}]}""", true)]
    [InlineData("""{"data":[{"embedding":[1]},{"embedding":[2]}]}""", true)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":0,"embedding":[2]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":2000000000,"embedding":[2]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":-1,"embedding":[2]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":1,"embedding":["2"]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":1,"embedding":[1e99]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":1,"embedding":[]}]}""", false)]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},7]}""", false)]
    [InlineData("""{"data":{}}""", false)]
    [InlineData("[]", false)]
    public async Task Each_text_gets_its_own_vector_or_the_answer_is_refused(string answer, bool isValid)
    {
        using var client = new TestClient(new ScriptedProvider().Answer(200, answer));

        var result = await EmbedAsync(client, ["a", "b"]);

        Assert.Equal(isValid ? null : LlmErrorKind.InvalidResponse, result.Error?.Kind);
        if (isValid)
            Assert.Equal([1f, 2f], result.Value!.Vectors.Select(vector => vector.Span[0]));
    }

    [Fact]
    public async Task A_call_that_is_wrong_in_itself_is_thrown()
    {
        using var client = new TestClient(new ScriptedProvider());

        await Assert.ThrowsAsync<ArgumentException>(() => EmbedAsync(client, []));
        await Assert.ThrowsAsync<ArgumentException>(() => EmbedAsync(client, ["a", null!]));
        await Assert.ThrowsAsync<ArgumentException>(() => EmbedAsync(client, ["a"], new EmbeddingOptions { Dimensions = 0 }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            OpenAiEndpoints.EmbedAsync(client.Transport, ["a"], null, "", "dimensions", default)
        );
    }

    [Fact]
    public async Task The_models_are_listed_with_what_the_server_says_of_them()
    {
        var provider = new ScriptedProvider()
            .Answer(200, Models)
            .Answer(
                200,
                """{"data":[{"id":"a","name":"Model A","context_length":4096},{"id":"b","context_window":131072,"max_completion_tokens":8192},{"id":"c","max_model_len":32768},{"id":7}]}"""
            );
        using var client = new TestClient(provider);

        var openAi = await OpenAiEndpoints.ListModelsAsync(client.Transport, default);
        var others = await OpenAiEndpoints.ListModelsAsync(client.Transport, default);

        Assert.Equal(["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6-luna"], openAi.Value!.Select(model => model.Id));
        Assert.Equal("openai", JsonText.String(openAi.Value![0].Raw, "owned_by"));
        Assert.Null(openAi.Value[0].ContextLength);
        Assert.Equal(["a", "b", "c"], others.Value!.Select(model => model.Id));
        Assert.Equal([4096L, 131072, 32768], others.Value!.Select(model => model.ContextLength));
        Assert.Equal(("Model A", 8192L), (others.Value![0].DisplayName, others.Value[1].MaxOutputTokens));
        Assert.Equal(
            ("GET", "https://api.test/v1/models", null),
            (provider.Sent[0].Method, provider.Sent[0].Url, provider.Sent[0].Body)
        );
    }

    [Theory]
    [InlineData("""[{"id":"a"},{"id":"b"}]""", 2)]
    [InlineData("""{"data":[]}""", 0)]
    [InlineData("{}", null)]
    [InlineData("""{"data":{"id":"a"}}""", null)]
    [InlineData("""{"data":null}""", null)]
    [InlineData("7", null)]
    [InlineData("""{"data":[{"id":"a"}],"has_more":true}""", null)]
    public async Task A_list_of_models_is_whole_or_an_error(string answer, int? count)
    {
        using var client = new TestClient(new ScriptedProvider().Answer(200, answer));

        var models = await OpenAiEndpoints.ListModelsAsync(client.Transport, default);

        Assert.Equal((count, count is null ? LlmErrorKind.InvalidResponse : null), (models.Value?.Count, models.Error?.Kind));
    }

    [Fact]
    public async Task Pages_are_followed_until_the_last_and_never_round_in_a_circle()
    {
        static string Page(string id) => $$"""{"data":[{"id":"{{id}}"}],"has_more":true,"last_id":"{{id}}"}""";
        var provider = new ScriptedProvider()
            .Answer(200, Page("a/1"))
            .Answer(200, """{"data":[{"id":"b"}],"has_more":false,"last_id":"b"}""");
        using var client = new TestClient(provider);

        var models = await OpenAiEndpoints.ListModelsAsync(client.Transport, default);

        Assert.Equal(["a/1", "b"], models.Value!.Select(model => model.Id));
        Assert.Equal("https://api.test/v1/models?after=a%2F1", provider.Sent[1].Url);

        provider.Answer(200, Page("a")).Answer(200, Page("a"));
        Assert.Equal(
            LlmErrorKind.InvalidResponse,
            (await OpenAiEndpoints.ListModelsAsync(client.Transport, default)).Error?.Kind
        );

        for (var i = 0; i < ModelPages.MaxPages; i++)
            provider.Answer(200, Page($"p{i}"));
        Assert.Equal(
            LlmErrorKind.InvalidResponse,
            (await OpenAiEndpoints.ListModelsAsync(client.Transport, default)).Error?.Kind
        );
    }

    private static Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        TestClient client,
        IReadOnlyList<string> texts,
        EmbeddingOptions? options = null
    ) => OpenAiEndpoints.EmbedAsync(client.Transport, texts, options, "text-embedding-3-small", "size", default);
}

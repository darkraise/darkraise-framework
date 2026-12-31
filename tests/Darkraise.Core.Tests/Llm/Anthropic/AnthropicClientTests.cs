using System.Text.Json.Nodes;
using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Anthropic.AnthropicTest;

namespace Darkraise.Tests.Llm.Anthropic;

public sealed class AnthropicClientTests
{
    [Fact]
    public async Task The_key_is_in_its_header_alone()
    {
        var logger = new RecordingLogger();
        var provider = new ScriptedProvider()
            .Stream(AnthropicDocFixtures.A20)
            .Answer(
                401,
                $$$"""{"type":"error","error":{"type":"authentication_error","message":"invalid key {{{Key}}}"},"request_id":"req_1"}"""
            );
        using var client = Client(provider, options => options.Logger = logger);

        await client.CompleteAsync(Request(null));
        var error = (await client.CompleteAsync(Request(null))).Error!;

        var sent = provider.Sent[0];
        Assert.Equal("https://api.anthropic.com/v1/messages", sent.Url);
        Assert.Equal($"Bearer {Key}", sent.Headers["Authorization"]);
        Assert.Equal("2026-10-21", sent.Headers["anthropic-version"]);
        Assert.DoesNotContain(sent.Headers, header => header.Key != "Authorization" && header.Value.Contains(Key));
        Assert.DoesNotContain(Key, sent.Body!);
        Assert.Equal((LlmErrorKind.Authentication, "invalid key [REDACTED]"), (error.Kind, error.Message));
        Assert.DoesNotContain(Key, error.ToString());
        Assert.DoesNotContain(Key, string.Join('\n', logger.Lines));
    }

    [Fact]
    public async Task The_version_and_the_beta_headers_are_the_callers_choice()
    {
        var provider = new ScriptedProvider().Stream(AnthropicDocFixtures.A20);
        using var client = Client(provider, options =>
        {
            options.Version = "2023-06-01";
            options.Headers["anthropic-beta"] = "a,b";
        });

        await client.CompleteAsync(Request(null));

        Assert.Equal("2023-06-01", provider.Sent[0].Headers["anthropic-version"]);
        Assert.Equal("a,b", provider.Sent[0].Headers["anthropic-beta"]);
    }

    [Fact]
    public void Settings_that_cannot_work_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new AnthropicClient("", Model));
        Assert.Throws<ArgumentNullException>(() => new AnthropicClient(null!, Model));
        Assert.Throws<ArgumentException>(() => new AnthropicClient(new AnthropicOptions { ApiKey = Key, Version = "" }));
        Assert.Throws<ArgumentException>(() =>
            new AnthropicClient(new AnthropicOptions { ApiKey = Key, DefaultMaxOutputTokens = 0 })
        );
        var error = Assert.Throws<ArgumentException>(() => new AnthropicClient(Key + "\n", Model));
        Assert.DoesNotContain(Key, error.ToString());
    }

    [Fact]
    public async Task The_prompt_is_counted_without_what_the_counting_call_refuses()
    {
        var provider = new ScriptedProvider().Answer(200, AnthropicDocFixtures.A27).Answer(200, "{}");
        using var client = Client(provider);
        var extra = new JsonObject
        {
            ["metadata"] = new JsonObject { ["user_id"] = "u" },
            ["thinking"] = new JsonObject { ["display"] = "omitted" },
            ["system"] = null,
        };
        var options = new ChatOptions
        {
            System = "You are a scientist",
            MaxOutputTokens = 5,
            StopSequences = ["END"],
            PromptCache = PromptCache.Brief,
            Reasoning = ReasoningEffort.High,
            Temperature = 1,
        };

        var counted = await client.CountTokensAsync(Request(options));
        var wrong = await client.CountTokensAsync(Request(options with { ExtraBody = extra }));

        Assert.Equal(2095, counted.Value);
        Assert.Equal("https://api.anthropic.com/v1/messages/count_tokens", provider.Sent[0].Url);
        AssertJson(
            """{"model":"claude-opus-5-6","system":"You are a scientist","messages":[{"role":"user","content":[{"type":"text","text":"Say hello."}]}],"thinking":{"type":"adaptive"},"output_config":{"effort":"high"}}""",
            JsonNode.Parse(provider.Sent[0].Body!)
        );
        Assert.Equal(LlmErrorKind.InvalidResponse, wrong.Error?.Kind);
        AssertJson(
            """{"model":"claude-opus-5-6","messages":[{"role":"user","content":[{"type":"text","text":"Say hello."}]}],"thinking":{"type":"adaptive","display":"omitted"},"output_config":{"effort":"high"}}""",
            JsonNode.Parse(provider.Sent[1].Body!)
        );
        await Assert.ThrowsAsync<ArgumentException>(() => client.CountTokensAsync(new ChatRequest { Messages = [] }));
    }

    [Fact]
    public async Task All_pages_of_the_models_are_read()
    {
        var provider = new ScriptedProvider()
            .Answer(200, AnthropicDocFixtures.A28)
            .Answer(
                200,
                """{"data":[{"id":"claude-haiku-5-5","max_input_tokens":1000000,"max_tokens":128000},{"id":7},7],"has_more":false,"last_id":"x"}"""
            );
        using var client = Client(provider);

        var models = (await client.ListModelsAsync()).Value!;

        Assert.Equal(["claude-opus-5-5", "claude-haiku-5-5"], models.Select(model => model.Id));
        Assert.Equal(
            ("Claude Opus 5.5", null, null),
            (models[0].DisplayName, models[0].ContextLength, models[0].MaxOutputTokens)
        );
        Assert.Equal((1_000_000L, 128_000L), (models[1].ContextLength, models[1].MaxOutputTokens));
        Assert.Equal("active", JsonText.String(models[0].Raw, "lifecycle"));
        Assert.Equal(
            ["https://api.anthropic.com/v1/models?limit=1000", "https://api.anthropic.com/v1/models?limit=1000&after_id=last_id"],
            provider.Sent.Select(sent => sent.Url)
        );
    }

    [Fact]
    public async Task A_registered_client_is_all_that_it_can_do()
    {
        var container = new ServiceContainer();
        container
            .AddAnthropic(options => (options.ApiKey, options.Model) = (Key, "a"))
            .AddAnthropic(options => (options.ApiKey, options.Model) = (Key, "b"), key: "second");

        var client = container.GetRequiredService<IChatClient>();

        Assert.Equal(("anthropic", "a"), (client.Provider, client.Model));
        Assert.Same(client, container.GetRequiredService<ITokenCounter>());
        Assert.Same(client, container.GetRequiredService<IModelCatalog>());
        Assert.Same(client, container.GetRequiredService<AnthropicClient>());
        Assert.Equal("b", container.GetRequiredKeyedService<IChatClient>("second").Model);
        container.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.CompleteAsync(Request(null)));
    }
}

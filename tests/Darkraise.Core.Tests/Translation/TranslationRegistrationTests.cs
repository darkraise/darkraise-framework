using Darkraise.DependencyInjection;
using Darkraise.Llm;
using Darkraise.Tests.Llm;
using Darkraise.Translation;

namespace Darkraise.Tests.Translation;

public sealed class TranslationRegistrationTests
{
    private static readonly TranslationInput Input = new(Languages.Russian, Languages.English, "Привет, рейнджер!");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddChatTranslator_TranslatesWithTheRegisteredClient()
    {
        using var client = new ScriptedChatClient().Answer("Hello, ranger!");
        using var container = new ServiceContainer();
        container.AddSingleton<IChatClient>(client);

        container.AddChatTranslator(options => options.Glossary = [new GlossaryTerm("рейнджер", "ranger")]);
        var translator = container.GetRequiredService<ITranslator>();
        var result = await translator.TranslateAsync(Input, Token);

        Assert.Equal("Hello, ranger!", result.TargetText);
        Assert.Contains("рейнджер = ranger", Assert.Single(client.Requests).Messages[0].Text);
        Assert.Same(translator, container.GetRequiredService<ITranslator>());
    }

    [Fact]
    public async Task AddChatTranslator_TakesTheClientOfAKey()
    {
        using var other = new ScriptedChatClient();
        using var local = new ScriptedChatClient().Answer("Hello, ranger!");
        using var container = new ServiceContainer();
        container.AddSingleton<IChatClient>(other);
        container.AddKeyedSingleton<IChatClient>("local", local);

        container.AddChatTranslator(clientKey: "local");
        var result = await container.GetRequiredService<ITranslator>().TranslateAsync(Input, Token);

        Assert.True(result.IsSuccessful);
        Assert.Single(local.Requests);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public void AddChatTranslator_WithoutAClientFailsWhenItIsResolved()
    {
        using var container = new ServiceContainer();

        container.AddChatTranslator();

        Assert.Throws<InvalidOperationException>(() => container.GetRequiredService<ITranslator>());
    }
}

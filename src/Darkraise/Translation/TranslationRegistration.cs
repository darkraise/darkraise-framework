using Darkraise.DependencyInjection;
using Darkraise.Llm;

namespace Darkraise.Translation;

/// <summary>Registers translators.</summary>
public static class TranslationRegistration
{
    /// <summary>
    /// Registers one <see cref="ChatTranslator"/> as <see cref="ITranslator"/> over the registered <see cref="IChatClient"/>.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="clientKey">The key of the chat client; null for the one without a key.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddChatTranslator(
        this IServiceRegistry registry,
        Action<ChatTranslatorOptions>? configure = null,
        string? clientKey = null
    ) =>
        registry.AddSingleton<ITranslator>(resolver =>
        {
            var options = new ChatTranslatorOptions();
            configure?.Invoke(options);
            var client = clientKey is null
                ? resolver.GetRequiredService<IChatClient>()
                : resolver.GetRequiredKeyedService<IChatClient>(clientKey);
            return new ChatTranslator(client, options);
        });
}

using Darkraise.DependencyInjection;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>Registers the Anthropic client.</summary>
public static class AnthropicRegistration
{
    /// <summary>Registers one <see cref="AnthropicClient"/>, also as each interface it has.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddAnthropic(
        this IServiceRegistry registry,
        Action<AnthropicOptions> configure,
        string? key = null
    ) => ClientRegistration.Add(registry, configure, options => new AnthropicClient(options), key);
}

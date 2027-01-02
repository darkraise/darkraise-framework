using Darkraise.DependencyInjection;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>Registers the Ollama client.</summary>
public static class OllamaRegistration
{
    /// <summary>Registers one <see cref="OllamaClient"/>, also as each interface it has.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddOllama(
        this IServiceRegistry registry,
        Action<OllamaOptions> configure,
        string? key = null
    ) => ClientRegistration.Add(registry, configure, options => new OllamaClient(options), key);
}

using Darkraise.DependencyInjection;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAi;

/// <summary>Registers the OpenAI client.</summary>
public static class OpenAiRegistration
{
    /// <summary>Registers one <see cref="OpenAiClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddOpenAi(
        this IServiceRegistry registry,
        Action<OpenAiOptions> configure,
        string? key = null
    ) => ClientRegistration.Add<OpenAiClient, OpenAiOptions>(registry, configure, options => new OpenAiClient(options), key);
}

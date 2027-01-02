using Darkraise.DependencyInjection;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>Registers a client for a compatible server.</summary>
public static class OpenAiCompatibleRegistration
{
    /// <summary>Registers one <see cref="OpenAiCompatibleClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddOpenAiCompatible(
        this IServiceRegistry registry,
        Action<OpenAiCompatibleOptions> configure,
        string? key = null
    ) =>
        ClientRegistration.Add<OpenAiCompatibleClient, OpenAiCompatibleOptions>(
            registry,
            configure,
            options => new OpenAiCompatibleClient(options),
            key
        );
}

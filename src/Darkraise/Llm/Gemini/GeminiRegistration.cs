using Darkraise.DependencyInjection;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Gemini;

/// <summary>Registers the Gemini client.</summary>
public static class GeminiRegistration
{
    /// <summary>Registers one <see cref="GeminiClient"/>, also as each interface it has; see <c>AddAnthropic</c>.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options.</param>
    /// <param name="key">The key of the services, for a program with several clients; null for none.</param>
    public static IServiceRegistry AddGemini(
        this IServiceRegistry registry,
        Action<GeminiOptions> configure,
        string? key = null
    ) => ClientRegistration.Add<GeminiClient, GeminiOptions>(registry, configure, options => new GeminiClient(options), key);
}

using Darkraise.DependencyInjection;
using Darkraise.Inference.Translation;
using Darkraise.Translation;

namespace Darkraise.Inference;

/// <summary>Registers models that run in this process.</summary>
public static class InferenceRegistration
{
    /// <summary>
    /// Registers a <see cref="MarianTranslator"/>, also as <see cref="ITranslator"/>. It is loaded when it is first asked for and
    /// lives as long as the container.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="path">The folder of the model.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddMarianTranslator(
        this IServiceRegistry registry,
        string path,
        Action<MarianTranslatorOptions>? configure = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return registry
            .AddSingleton(_ => MarianTranslator.Load(path, configure))
            .AddSingleton<ITranslator>(resolver => resolver.GetRequiredService<MarianTranslator>());
    }
}

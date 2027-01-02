using Darkraise.DependencyInjection;
using Darkraise.Inference.Translation;
using Darkraise.Llm;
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

    /// <summary>
    /// Registers a <see cref="LanguageModel"/> and its <see cref="IChatClient"/>. The model is loaded when one of them is first
    /// asked for and lives as long as the container.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="path">The <c>.gguf</c> file or the folder of the model.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="key">The key of both; null for none.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddLanguageModel(
        this IServiceRegistry registry,
        string path,
        Action<LanguageModelOptions>? configure = null,
        string? key = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return key is null
            ? registry
                .AddSingleton(_ => LanguageModel.Load(path, configure))
                .AddSingleton(resolver => resolver.GetRequiredService<LanguageModel>().AsChatClient())
            : registry
                .AddKeyedSingleton(key, _ => LanguageModel.Load(path, configure))
                .AddKeyedSingleton(key, resolver => resolver.GetRequiredKeyedService<LanguageModel>(key).AsChatClient());
    }

    /// <summary>
    /// Registers an <see cref="EmbeddingModel"/>, also as <see cref="IEmbeddingClient"/>. It is loaded when it is first asked for and
    /// lives as long as the container.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="path">The folder or the <c>.gguf</c> file of the model.</param>
    /// <param name="configure">Sets the options; null for the defaults.</param>
    /// <param name="key">The key of both; null for none.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddEmbeddingModel(
        this IServiceRegistry registry,
        string path,
        Action<EmbeddingModelOptions>? configure = null,
        string? key = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return key is null
            ? registry
                .AddSingleton(_ => EmbeddingModel.Load(path, configure))
                .AddSingleton<IEmbeddingClient>(resolver => resolver.GetRequiredService<EmbeddingModel>())
            : registry
                .AddKeyedSingleton(key, _ => EmbeddingModel.Load(path, configure))
                .AddKeyedSingleton<IEmbeddingClient>(key, resolver => resolver.GetRequiredKeyedService<EmbeddingModel>(key));
    }
}

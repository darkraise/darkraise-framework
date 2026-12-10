using Darkraise.DependencyInjection;

namespace Darkraise.Audio;

/// <summary>Registers the audio services.</summary>
public static class AudioRegistration
{
    /// <summary>Adds a singleton <see cref="AudioDecoderRegistry"/> of every decoder in core.</summary>
    /// <param name="registry">The registry.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddAudio(this IServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddSingleton(_ => AudioDecoderRegistry.CreateDefault());
        return registry;
    }
}

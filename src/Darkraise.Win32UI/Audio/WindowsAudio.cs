using Darkraise.Audio;
using Darkraise.DependencyInjection;

namespace Darkraise.Win32UI.Audio;

/// <summary>Adds the Windows audio decoders: MP3 through Media Foundation.</summary>
public static class WindowsAudio
{
    /// <summary>A registry of <paramref name="registry"/>'s decoders, then <see cref="MediaFoundationAudioDecoder"/>.</summary>
    /// <param name="registry">The registry to extend.</param>
    /// <returns>The new registry.</returns>
    public static AudioDecoderRegistry WithWindowsAudio(this AudioDecoderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.With(new MediaFoundationAudioDecoder());
    }

    /// <summary>Adds a singleton <see cref="AudioDecoderRegistry"/> of every core decoder and the Windows ones.</summary>
    /// <param name="services">The registry.</param>
    /// <returns><paramref name="services"/>.</returns>
    public static IServiceRegistry AddWindowsAudio(this IServiceRegistry services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(_ => AudioDecoderRegistry.CreateDefault().WithWindowsAudio());
        return services;
    }
}

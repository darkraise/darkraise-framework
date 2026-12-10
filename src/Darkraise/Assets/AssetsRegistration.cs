using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Assets;

/// <summary>Registers the asset services.</summary>
public static class AssetsRegistration
{
    /// <summary>
    /// Adds a <see cref="ThumbnailService"/> that previews the images of the default codec registry, SVG files through
    /// <see cref="ThumbnailServiceOptions.SvgRasterizer"/>, the models of the default reader registry and audio files
    /// through <see cref="ThumbnailServiceOptions.AudioDecoders"/>.
    /// </summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the service's options, such as its cache folder.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddAssets(this IServiceRegistry registry, Action<ThumbnailServiceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var options = new ThumbnailServiceOptions();
        configure?.Invoke(options);
        registry.AddSingleton(_ => new ThumbnailService(
            [
                new ImagePreviewProvider(CodecRegistry.CreateDefault()),
                new SvgPreviewProvider(options.SvgRasterizer),
                new ModelPreviewProvider(),
                new AudioPreviewProvider(options.AudioDecoders),
            ],
            options
        ));
        return registry;
    }
}

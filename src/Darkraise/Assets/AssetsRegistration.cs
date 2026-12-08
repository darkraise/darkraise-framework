using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Assets;

/// <summary>Registers the asset services.</summary>
public static class AssetsRegistration
{
    /// <summary>Adds a <see cref="ThumbnailService"/> that previews the images of the default codec registry.</summary>
    /// <param name="registry">The registry.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddAssets(this IServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddSingleton(_ => new ThumbnailService([new ImagePreviewProvider(CodecRegistry.CreateDefault())]));
        return registry;
    }
}

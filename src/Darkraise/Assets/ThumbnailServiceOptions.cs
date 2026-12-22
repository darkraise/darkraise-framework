using Darkraise.Imaging;
using Darkraise.Imaging.Svg;

namespace Darkraise.Assets;

/// <summary>How a <see cref="ThumbnailService"/> renders and what it keeps on disk.</summary>
public sealed class ThumbnailServiceOptions
{
    /// <summary>The most thumbnails rendered at the same time; at least 1.</summary>
    public int MaxConcurrency { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>
    /// The folder rendered thumbnails are kept in, such as <see cref="UserCacheDirectory"/>; nothing is kept when null.
    /// A thumbnail is kept by its entry's path, length and modification time and by the size asked for, so an entry
    /// that did not change is not decoded again, by this service or a later one.
    /// </summary>
    public string? CacheDirectory { get; set; }

    /// <summary>
    /// The most bytes the files of <see cref="CacheDirectory"/> take. Past it, the thumbnails used longest ago are
    /// deleted.
    /// </summary>
    public long CacheSizeLimit { get; set; } = 1L << 30;

    /// <summary>The largest size asked for that is kept in <see cref="CacheDirectory"/>; a larger one is rendered each time.</summary>
    public int MaxCachedDimension { get; set; } = 512;

    /// <summary>
    /// The rasteriser <see cref="AssetsRegistration.AddAssets"/> gives its <see cref="SvgPreviewProvider"/>; without one an
    /// SVG thumbnail fails with <see cref="SvgPreviewProvider.NoRasterizerMessage"/>.
    /// </summary>
    public ISvgRasterizer? SvgRasterizer { get; set; }

    /// <summary>
    /// The decoders <see cref="AssetsRegistration.AddAssets"/> gives its <see cref="AudioPreviewProvider"/>; a host adds
    /// the platform's, such as MP3 on Windows.
    /// </summary>
    public Darkraise.Audio.AudioDecoderRegistry AudioDecoders { get; set; } =
        Darkraise.Audio.AudioDecoderRegistry.CreateDefault();

    /// <summary>The thumbnail folder of an application in the user's profile.</summary>
    /// <param name="applicationName">The application's folder name: ASCII letters, digits and hyphens.</param>
    /// <returns>The folder's full path; it need not exist.</returns>
    /// <exception cref="ArgumentException">The name is not one folder name.</exception>
    public static string UserCacheDirectory(string applicationName)
    {
        ApplicationPaths.Validate(applicationName);
        // Not verified: where the folder does not exist yet, the verified lookup answers with an empty path.
        string profile = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify
        );
        return Path.Combine(profile, applicationName, "thumbnails");
    }
}

using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

/// <summary>Turns a catalogue entry into pixels of a requested size. Implementations are safe to call concurrently.</summary>
public interface IAssetPreviewProvider
{
    /// <summary>Whether this provider previews <paramref name="entry"/>.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>True when <see cref="CreatePreview"/> may be called for it.</returns>
    bool CanPreview(AssetEntry entry);

    /// <summary>
    /// Renders <paramref name="entry"/> in <see cref="AssetPreview.Format"/>, scaled down so that neither side is longer
    /// than <paramref name="maxDimension"/>. A smaller asset is not scaled up.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="maxDimension">The longest side allowed, in pixels.</param>
    /// <param name="cancellationToken">Cancels the render.</param>
    /// <returns>The pixels, which the caller owns.</returns>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The file cannot be decoded, or is larger than the provider allows.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default);
}

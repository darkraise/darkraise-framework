using Darkraise.Graphics.Svg;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;

namespace Darkraise.Assets;

/// <summary>Previews SVG files.</summary>
/// <param name="rasterizer">What draws them; null for <see cref="SvgRasterizer.Default"/>.</param>
public sealed class SvgPreviewProvider(ISvgRasterizer? rasterizer = null) : IAssetPreviewProvider
{
    /// <inheritdoc/>
    public bool CanPreview(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return SvgDocument.IsSvgPath(entry.Path);
    }

    /// <inheritdoc/>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] document = ReadDocument(entry.Path);
        SvgDocumentInfo info = SvgDocument.Read(document, cancellationToken);
        return (rasterizer ?? SvgRasterizer.Default).Rasterize(document, info, Fill(info, maxDimension), cancellationToken);
    }

    /// <summary>
    /// The whole document drawn so its longer side is <paramref name="maxDimension"/>. A vector scales without loss, so a
    /// small document (a 16 x 16 icon) is drawn at the thumbnail's size rather than left small: unlike
    /// <see cref="SvgRasterRequest.Whole"/>, a preview is enlarged as well as reduced.
    /// </summary>
    internal static SvgRasterRequest Fill(SvgDocumentInfo info, int maxDimension)
    {
        double scale = maxDimension / Math.Max(info.Width, info.Height);
        int width = Math.Clamp((int)Math.Round(info.Width * scale), 1, maxDimension);
        int height = Math.Clamp((int)Math.Round(info.Height * scale), 1, maxDimension);
        return new SvgRasterRequest(new RectD(0, 0, info.Width, info.Height), width, height);
    }

    /// <summary>The bytes of the SVG file at <paramref name="path"/>, refused past <see cref="SvgDocument.MaxBytes"/>.</summary>
    /// <exception cref="ImageLimitExceededException">The file is larger than <see cref="SvgDocument.MaxBytes"/>.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static byte[] ReadDocument(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > SvgDocument.MaxBytes)
            throw new ImageLimitExceededException(
                $"The SVG document is {stream.Length:N0} bytes; at most {SvgDocument.MaxBytes:N0} are read."
            );

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}

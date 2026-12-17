using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>Previews the raster images a <see cref="CodecRegistry"/> decodes; SVG files are <see cref="SvgPreviewProvider"/>'s.</summary>
/// <param name="codecs">The codecs to decode with.</param>
/// <param name="limits">The sizes a preview refuses to decode; <see cref="DefaultLimits"/> when null.</param>
public sealed class ImagePreviewProvider(CodecRegistry codecs, DecodeLimits? limits = null) : IAssetPreviewProvider
{
    private readonly CodecRegistry _codecs = codecs ?? throw new ArgumentNullException(nameof(codecs));
    private readonly DecodeLimits _limits = limits ?? DefaultLimits;

    /// <summary>
    /// The limits of a preview: 16,384 pixels a side, 8,192 x 8,192 pixels in all (256 MB decoded) and 512 MB
    /// decompressed. Several previews decode at once, so they are well below <see cref="DecodeLimits.Default"/>.
    /// </summary>
    public static DecodeLimits DefaultLimits { get; } =
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 8_192 * 8_192,
            MaxDecompressedBytes = 512 * 1024 * 1024,
        };

    /// <inheritdoc/>
    public bool CanPreview(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind == AssetKind.Image && !SvgDocument.IsSvgPath(entry.Path);
    }

    /// <inheritdoc/>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        using IByteSource source = ByteSource.FromFile(entry.Path);
        PixelBuffer decoded = _codecs.DecodeToBuffer(
            source,
            limits: _limits,
            target: AssetPreview.Format,
            extensionHint: Path.GetExtension(entry.Path),
            cancellationToken: cancellationToken
        );
        int longer = Math.Max(decoded.Width, decoded.Height);
        if (longer <= maxDimension)
            return decoded;

        using (decoded)
            return AssetPreview.Scale(decoded, new RectI(0, 0, decoded.Width, decoded.Height), maxDimension, cancellationToken);
    }
}

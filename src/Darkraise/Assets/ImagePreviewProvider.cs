using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>
/// Previews the raster images a <see cref="CodecRegistry"/> decodes, and camera raw files by a preview stored in them, or else
/// as the registry's codecs read them, turned as their orientation says. SVG files are <see cref="SvgPreviewProvider"/>'s.
/// </summary>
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
    /// <exception cref="UnsupportedFormatException">
    /// No codec recognises the content, or the file is a camera raw without a stored preview that no codec reads: a raw is not
    /// developed here.
    /// </exception>
    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);
        cancellationToken.ThrowIfCancellationRequested();

        using IByteSource source = ByteSource.FromFile(entry.Path);
        string extension = Path.GetExtension(entry.Path);
        PixelBuffer decoded = RawFormats.Find(RawSniffer.Identify(source, extension)) is not null
            ? DecodeRaw(source, extension, maxDimension, cancellationToken)
            : Decode(source, extension, cancellationToken);
        int longer = Math.Max(decoded.Width, decoded.Height);
        if (longer <= maxDimension)
            return OrientingSink.Upright(decoded);

        PixelBuffer scaled;
        using (decoded)
        {
            var whole = new RectI(0, 0, decoded.Width, decoded.Height);
            scaled = AssetPreview.Scale(decoded, whole, maxDimension, cancellationToken);
            scaled.Orientation = decoded.Orientation;
        }

        return OrientingSink.Upright(scaled);
    }

    private PixelBuffer Decode(IByteSource source, string extension, CancellationToken cancellationToken) =>
        _codecs.DecodeToBuffer(
            source,
            limits: _limits,
            target: AssetPreview.Format,
            extensionHint: extension,
            cancellationToken: cancellationToken
        );

    private PixelBuffer DecodeRaw(IByteSource source, string extension, int maxDimension, CancellationToken cancellationToken)
    {
        FileFormatException refusal;
        try
        {
            using var buffer = new BufferSink();
            var options = new ColorConversionOptions { TargetFormat = AssetPreview.Format };
            var sink = new ColorConvertingSink(buffer, ColorProfile.SRgb, options, cancellationToken);
            var target = new SizeI(maxDimension, maxDimension);
            if (new RawDecoder().DecodePreview(source, _limits, target, sink, cancellationToken))
                return buffer.TakeBuffer();
            refusal = new UnsupportedFormatException("The camera raw file has no preview.");
        }
        catch (FileFormatException exception)
        {
            refusal = exception;
        }

        // Its first picture may be stored in a form that is no preview to the raw decoder, such as 16-bit grey, and the
        // registry may hold a host's own raw codec.
        try
        {
            return Decode(source, extension, cancellationToken);
        }
        catch (FileFormatException)
        {
            throw refusal;
        }
    }
}

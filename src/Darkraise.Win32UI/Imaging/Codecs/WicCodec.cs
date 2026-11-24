using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>
/// The shared decoder of the Windows Imaging Component codecs: frame 0 only, converted by WIC to
/// <see cref="PixelFormat.Bgra8"/>, or to <see cref="PixelFormat.Rgba16"/> for a source deeper than 8 bits.
/// </summary>
public abstract class WicCodec : IImageCodec
{
    // One factory for every WIC codec in the process: codecs are stateless and shared, and the imaging factory is
    // free-threaded, so nothing ever needs to release it before the process ends.
    private static readonly Lazy<WicFactory> SharedFactory = new(() => new WicFactory(), LazyThreadSafetyMode.ExecutionAndPublication);

    private static ReadOnlySpan<byte> ExifPrefix => "Exif\0\0"u8;

    /// <summary>Creates the decoder for one format.</summary>
    /// <param name="format">The format the codec decodes.</param>
    /// <param name="metadataSupport">The metadata blocks the format can hold.</param>
    private protected WicCodec(ImageFormatInfo format, MetadataSupport metadataSupport)
    {
        Format = format;
        MetadataSupport = metadataSupport;
    }

    /// <inheritdoc />
    public ImageFormatInfo Format { get; }

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport { get; }

    /// <inheritdoc />
    public abstract int SniffLength { get; }

    /// <inheritdoc />
    public abstract bool Sniff(ReadOnlySpan<byte> header);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        byte[] bytes = ReadAll(source, limits);
        return Describe(new WicDecoder(SharedFactory.Value).Identify(bytes, limits, cancellationToken));
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">The request names a frame other than 0.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        byte[] bytes = ReadAll(source, request.Limits);
        return Describe(new WicDecoder(SharedFactory.Value).Decode(bytes, request.Limits, request.Region, sink, cancellationToken));
    }

    /// <inheritdoc />
    public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"The Windows {Format.DisplayName} codec does not encode.");

    private ImageInfo Describe(WicImage image) =>
        new()
        {
            FormatId = Format.Id,
            Width = image.Width,
            Height = image.Height,
            PixelFormat = image.Deep ? PixelFormat.Rgba16 : PixelFormat.Bgra8,
            BitsPerSample = image.Deep ? 16 : 8,
            FrameCount = image.FrameCount,
            Orientation = image.Orientation,
            IccProfile = image.IccProfile,
            Exif = NormaliseExif(image.Exif),
            Xmp = image.Xmp,
            Iptc = image.Iptc,
        };

    // The contract's EXIF block starts at the TIFF byte-order mark. WIC serialises a JPEG's EXIF as its APP1 payload,
    // "Exif\0\0" first; that prefix (and an APP1 marker before it, should WIC ever write one) is cut here. A block
    // that does not reach a byte-order mark is not an EXIF block the contract can carry, so it is dropped.
    internal static byte[]? NormaliseExif(byte[]? block)
    {
        if (block is null)
            return null;
        ReadOnlySpan<byte> bytes = block;
        int start = 0;
        if (bytes.StartsWith(ExifPrefix))
            start = ExifPrefix.Length;
        else if (bytes.Length >= 4 + ExifPrefix.Length && bytes[0] == 0xFF && bytes[1] == 0xE1 && bytes[4..].StartsWith(ExifPrefix))
            start = 4 + ExifPrefix.Length;
        ReadOnlySpan<byte> tiff = bytes[start..];
        if (!tiff.StartsWith("II*\0"u8) && !tiff.StartsWith("MM\0*"u8))
            return null;
        return start == 0 ? block : tiff.ToArray();
    }

    private static byte[] ReadAll(IByteSource source, DecodeLimits limits)
    {
        long length = source.Length;
        if (length > limits.MaxInputBytes || length > Array.MaxLength)
            throw new ImageLimitExceededException($"The source is {length} bytes; the limit is {Math.Min(limits.MaxInputBytes, Array.MaxLength)}.");
        var bytes = new byte[length];
        if (source.ReadAt(0, bytes) != bytes.Length)
            throw new MalformedFileException("The source ended before its reported length.");
        return bytes;
    }
}

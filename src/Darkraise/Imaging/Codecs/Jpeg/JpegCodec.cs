using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// The JPEG codec, a managed port of libjpeg-turbo 3.1.4.1: identifies baseline, extended, progressive, arithmetic and
/// lossless files and reports their EXIF, XMP, ICC and IPTC blocks.
/// </summary>
public sealed class JpegCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public JpegCodec() { }

    private static readonly ImageFormatInfo Info = new("jpeg", "JPEG", ["image/jpeg"], [".jpg", ".jpeg", ".jpe", ".jfif"]);

    private static readonly PixelFormat[] EncodableFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Rgb8,
        PixelFormat.Rgba8,
        PixelFormat.Bgra8,
    ];

    private static readonly PixelFormat InvertedCmyk8 = new(ColorModel.Cmyk, SampleType.UInt8, inverted: true);
    private static readonly PixelFormat InvertedCmyk16 = new(ColorModel.Cmyk, SampleType.UInt16, inverted: true);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodableFormats;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport =>
        MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc;

    /// <inheritdoc />
    public int SniffLength => 3;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(source),
            limits,
            stopAtFirstSos: true,
            cancellationToken
        );
        return Describe(headers);
    }

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("JPEG decoding is not implemented yet.");

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("JPEG encoding is not implemented yet.");

    private static ImageInfo Describe(JpegHeaders headers)
    {
        JpegFrame frame = headers.Frame;
        JpegMetadata metadata = headers.Metadata;
        return new ImageInfo
        {
            FormatId = Info.Id,
            Width = frame.Width,
            Height = frame.Height,
            PixelFormat = NativeFormat(headers),
            BitsPerSample = frame.Precision,
            FrameCount = 1,
            Orientation = metadata.Orientation,
            IccProfile = metadata.IccProfile,
            Exif = metadata.Exif,
            Xmp = metadata.Xmp,
            Iptc = metadata.Iptc,
        };
    }

    // Precision 8 or less gives 8-bit samples, above 8 gives 16-bit ones; CMYK is inverted when an Adobe APP14 is present.
    private static PixelFormat NativeFormat(JpegHeaders headers)
    {
        bool wide = headers.Frame.Precision > 8;
        return JpegColorSpaceRules.Resolve(headers) switch
        {
            JpegColorSpace.Gray => wide ? PixelFormat.Gray16 : PixelFormat.Gray8,
            JpegColorSpace.YCbCr or JpegColorSpace.Rgb => wide ? PixelFormat.Rgb16 : PixelFormat.Rgb8,
            _ when headers.Adobe is not null => wide ? InvertedCmyk16 : InvertedCmyk8,
            _ => wide ? PixelFormat.Cmyk16 : PixelFormat.Cmyk8,
        };
    }
}

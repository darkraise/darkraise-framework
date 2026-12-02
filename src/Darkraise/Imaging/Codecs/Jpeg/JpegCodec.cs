using System.Buffers;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// The JPEG codec, a managed port of libjpeg-turbo 3.1.4.1: identifies and decodes baseline, extended, progressive,
/// arithmetic and lossless files (DCT files also at 1/2, 1/4 or 1/8 scale), with their EXIF, XMP, ICC and IPTC blocks, and
/// encodes baseline, optimized or progressive files.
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
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        if (request.Region is not null && request.TargetSize is not null)
            throw new ArgumentException(
                $"A request cannot carry both {nameof(DecodeRequest.Region)} and {nameof(DecodeRequest.TargetSize)}.",
                nameof(request)
            );
        cancellationToken.ThrowIfCancellationRequested();
        return JpegDecoder.Decode(ReadAll(source, request.Limits, cancellationToken), request, sink, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Options other than <see cref="JpegEncoderOptions"/> encode at its defaults with their metadata. Nothing reaches
    /// <paramref name="output"/> unless the encode succeeds: the file is built in memory first.
    /// </remarks>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var jpegOptions = options as JpegEncoderOptions ?? new JpegEncoderOptions { Metadata = options.Metadata };
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelFormat format = frame.Current.Buffer.Format;
        if (Array.IndexOf(EncodableFormats, format) < 0)
            throw new ArgumentException($"JPEG encodes {string.Join(", ", EncodableFormats)}, not {format}.", nameof(frames));

        ArrayBufferWriter<byte> encoded = JpegEncoder.Build(frame.Current, jpegOptions.Metadata, jpegOptions, cancellationToken);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("JPEG encodes a single frame.", nameof(frames));
        output.Write(encoded.WrittenSpan);
    }

    internal static ImageInfo Describe(JpegHeaders headers)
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

    // The decoder runs over one array, so markers, restart resync and a premature end never meet a window edge. The
    // length is checked before the array is allocated, and the token between reads, since a slow source may return little
    // at a time.
    private static byte[] ReadAll(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        long length = source.Length;
        if (length > limits.MaxInputBytes || length > Array.MaxLength)
            throw new ImageLimitExceededException(
                $"The JPEG is {length} bytes; the limit is {Math.Min(limits.MaxInputBytes, Array.MaxLength)}."
            );
        byte[] input = AllocationHook.Allocate<byte>(length);
        int filled = 0;
        while (filled < input.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(filled, input.AsSpan(filled));
            if (read <= 0)
                return input[..filled];
            filled += read;
        }
        return input;
    }

    // Precision 8 or less gives 8-bit samples, above 8 gives 16-bit ones; CMYK is inverted when an Adobe APP14 is present.
    internal static PixelFormat NativeFormat(JpegHeaders headers)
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

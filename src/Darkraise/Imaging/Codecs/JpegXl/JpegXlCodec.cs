using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>
/// The JPEG XL codec (ISO/IEC 18181), ported from libjxl 0.11.2: bare codestreams and the box container, its
/// <c>jxlp</c> parts, <c>Exif</c>, <c>xml </c> and <c>brob</c> boxes included.
/// </summary>
/// <remarks>
/// <see cref="Identify"/> and <see cref="ReadInfo"/> read the headers, every frame header and table of contents, and
/// the metadata boxes, never pixel data: frame counts and delays count displayed frames, as libjxl coalesces layers
/// into them, and <see cref="ImageInfo.IccProfile"/> is the embedded profile or, for an enumerated colour encoding, the
/// profile libjxl synthesises. Orientation is reported, never applied. Decoding pixels is not available yet:
/// <see cref="Decode"/> and <see cref="DecodeFrames"/> throw <see cref="UnsupportedFormatException"/> for a valid file.
/// Failures are <see cref="MalformedFileException"/>, <see cref="UnsupportedFormatException"/> and
/// <see cref="ImageLimitExceededException"/>. Encoding is not supported.
/// </remarks>
public sealed class JpegXlCodec : IImageCodec
{
    internal const string FormatId = "jxl";

    private static readonly ImageFormatInfo Info = new(FormatId, "JPEG XL", ["image/jxl"], [".jxl"]);

    /// <summary>Creates the codec; it holds no state.</summary>
    public JpegXlCodec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 12;

    /// <summary>Tells whether <paramref name="header"/> starts a bare codestream (FF 0A) or the container's signature box.</summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True for a JPEG XL file.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => JxlBoxes.IsBareCodestream(header) || header.StartsWith(JxlBoxes.Signature);

    /// <summary>Reads the image's description without decoding its pixels.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, cancellationToken).ToImageInfo();

    /// <summary>Reads what the file states beyond <see cref="Identify"/>: its colour encoding, bit depth, tone mapping,
    /// extra channels, preview and whether the original JPEG can be rebuilt.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public JpegXlInfo ReadInfo(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, cancellationToken).ToJpegXlInfo();

    /// <summary>Not available yet: validates the file, then throws <see cref="UnsupportedFormatException"/>.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="request">The frame, region and limits.</param>
    /// <param name="sink">Would receive the header and rows.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">Always, for a valid file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        Read(source, request.Limits, cancellationToken);
        throw NotYet();
    }

    /// <summary>Not available yet: validates the file, then throws <see cref="UnsupportedFormatException"/>.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="request">The limits.</param>
    /// <param name="sink">Would receive the frames.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">Always, for a valid file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        Read(source, request.Limits, cancellationToken);
        throw NotYet();
    }

    /// <summary>Not supported: the codec does not encode.</summary>
    /// <param name="frames">Unused.</param>
    /// <param name="output">Unused.</param>
    /// <param name="options">Unused.</param>
    /// <param name="cancellationToken">Unused.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The JPEG XL codec does not encode.");

    private static UnsupportedFormatException NotYet() => new("JPEG XL pixel decoding is not available yet.");

    private static JxlFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        var readLimits = new JxlReadLimits(limits.MaxMetadataBytes, limits.MaxItems);
        var codestream = JxlCodestream.Open(source, readLimits, cancellationToken);
        var header = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits);
        var codec = header.Codec;
        JxlFrameScan.CheckSize(limits, codec.Width, codec.Height);
        if (codec.Image.PreviewSize is { } preview)
        {
            JxlFrameScan.CheckSize(limits, preview.Width, preview.Height);
        }

        var scan = JxlFrameScan.Read(codestream, header, limits, cancellationToken);
        byte[]? exif = null,
            xmp = null;
        bool jbrd = false;
        foreach (var box in codestream.Boxes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (box.Type)
            {
                case JxlBoxes.Exif when exif is null:
                    exif = ExifBlock(Payload(source, box.PayloadOffset, box.PayloadSize, limits), box.Offset);
                    break;
                case JxlBoxes.Xml when xmp is null:
                    xmp = Payload(source, box.PayloadOffset, box.PayloadSize, limits);
                    break;
                case JxlBoxes.Brob when box.PayloadSize >= 4:
                    uint inner = BinaryPrimitives.ReadUInt32BigEndian(Payload(source, box.PayloadOffset, 4, limits));
                    if (inner == JxlBoxes.Exif && exif is null)
                    {
                        exif = ExifBlock(Inflate(source, box, limits), box.Offset);
                    }
                    else if (inner == JxlBoxes.Xml && xmp is null)
                    {
                        xmp = Inflate(source, box, limits);
                    }

                    break;
                case JxlBoxes.Jbrd:
                    jbrd = true;
                    break;
            }
        }

        return new JxlFile(header, scan, exif, xmp, jbrd);
    }

    private static byte[] Payload(IByteSource source, long offset, long length, DecodeLimits limits)
    {
        if (length > limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"A JPEG XL metadata box at {offset} holds {length} bytes, over the MaxMetadataBytes limit of {limits.MaxMetadataBytes}."
            );
        }

        byte[] bytes = new byte[length];
        if (source.ReadAt(offset, bytes) != length)
        {
            throw new MalformedFileException($"The JPEG XL box payload at {offset} ends early.");
        }

        return bytes;
    }

    // An Exif box holds the offset of the TIFF header after a 4-byte field, then the block.
    private static byte[] ExifBlock(byte[] payload, long offset)
    {
        if (payload.Length < 4)
        {
            throw new MalformedFileException($"The JPEG XL Exif box at {offset} has no TIFF header offset.");
        }

        uint skip = BinaryPrimitives.ReadUInt32BigEndian(payload);
        if (skip > payload.Length - 4)
        {
            throw new MalformedFileException($"The JPEG XL Exif box at {offset} puts its TIFF header past its end.");
        }

        return payload[(int)(4 + skip)..];
    }

    // A brob box's payload after its inner type, Brotli-compressed, inflated no further than MaxMetadataBytes.
    private static byte[] Inflate(IByteSource source, JxlBox box, DecodeLimits limits)
    {
        byte[] compressed = Payload(source, box.PayloadOffset + 4, box.PayloadSize - 4, limits);
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var brotli = new BrotliStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[16_384];
            int read;
            while ((read = brotli.Read(buffer)) > 0)
            {
                if (output.Length + read > limits.MaxMetadataBytes)
                {
                    throw new ImageLimitExceededException(
                        $"The JPEG XL brob box at {box.Offset} inflates past the MaxMetadataBytes limit of {limits.MaxMetadataBytes}."
                    );
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        // BrotliStream reports invalid data with InvalidOperationException and a truncated stream with InvalidDataException.
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
        {
            throw new MalformedFileException($"The JPEG XL brob box at {box.Offset} is not a valid Brotli stream.", e);
        }
    }

    private sealed record JxlFile(JxlHeaderInfo Header, JxlFrameScan Scan, byte[]? Exif, byte[]? Xmp, bool HasJpegReconstruction)
    {
        private JxlImageMetadata Image => Header.Codec.Image;

        public ImageInfo ToImageInfo()
        {
            var displayed = Scan.Displayed.ToList();
            AnimationInfo? animation = null;
            if (Image.Animation is { } header)
            {
                animation = new AnimationInfo
                {
                    LoopCount = (int)Math.Min(header.NumLoops, int.MaxValue),
                    FrameDelays = [.. displayed.Select(frame => Delay(frame.Header.Duration, header))],
                };
            }

            return new ImageInfo
            {
                FormatId = FormatId,
                Width = (int)Header.Codec.Width,
                Height = (int)Header.Codec.Height,
                PixelFormat = NativeFormat(Image),
                BitsPerSample = (int)Image.BitDepth.BitsPerSample,
                FrameCount = displayed.Count,
                Animation = animation,
                Orientation = Image.Orientation,
                IccProfile = Header.Icc ?? JxlIccProfiles.Create(Image.ColorEncoding),
                Exif = Exif,
                Xmp = Xmp,
            };
        }

        public JpegXlInfo ToJpegXlInfo() =>
            new()
            {
                Width = (int)Header.Codec.Width,
                Height = (int)Header.Codec.Height,
                Orientation = Image.Orientation,
                ColorEncoding = Public(Image.ColorEncoding),
                XybEncoded = Image.XybEncoded,
                BitsPerSample = (int)Image.BitDepth.BitsPerSample,
                ExponentBitsPerSample = (int)Image.BitDepth.ExponentBitsPerSample,
                IntensityTarget = Image.ToneMapping.IntensityTarget,
                MinNits = Image.ToneMapping.MinNits,
                RelativeToMaxDisplay = Image.ToneMapping.RelativeToMaxDisplay,
                LinearBelow = Image.ToneMapping.LinearBelow,
                ExtraChannels = [.. Image.ExtraChannels.Select(Public)],
                PreviewSize = Image.PreviewSize is { } preview ? new SizeI((int)preview.Width, (int)preview.Height) : null,
                HasJpegReconstruction = HasJpegReconstruction,
                FrameNames = [.. Scan.Displayed.Select(frame => frame.Header.Name)],
            };

        // D4: CMYK for a Black channel; Float32 for float, deep or HDR samples; alpha as signalled.
        private static PixelFormat NativeFormat(JxlImageMetadata image)
        {
            var depth = image.BitDepth;
            if (image.Find(JxlExtraChannelType.Black) is not null)
            {
                return depth.FloatingPoint || depth.BitsPerSample > 8 ? PixelFormat.Cmyk16 : PixelFormat.Cmyk8;
            }

            var color = image.ColorEncoding;
            bool hdr =
                color.Transfer is JxlTransfer.Pq or JxlTransfer.Hlg
                || image.ToneMapping.IntensityTarget > JxlToneMappingInfo.DefaultIntensityTarget;
            var sample =
                depth.FloatingPoint || depth.BitsPerSample > 16 || hdr ? SampleType.Float32
                : depth.BitsPerSample > 8 ? SampleType.UInt16
                : SampleType.UInt8;
            var alpha = image.Find(JxlExtraChannelType.Alpha) switch
            {
                null => AlphaMode.None,
                { AlphaAssociated: true } => AlphaMode.Premultiplied,
                _ => AlphaMode.Straight,
            };
            return color.ColorSpace == JxlColorSpace.Gray
                ? new PixelFormat(ColorModel.Gray, sample, alpha)
                : new PixelFormat(ColorModel.Rgb, sample, alpha, ChannelOrder.Rgb);
        }

        private static TimeSpan Delay(uint duration, JxlAnimationHeader header) =>
            TimeSpan.FromTicks(
                (long)((Int128)duration * header.TpsDenominator * TimeSpan.TicksPerSecond / Math.Max(header.TpsNumerator, 1u))
            );

        private static JpegXlColorEncoding Public(JxlColorEncoding encoding)
        {
            var white = encoding.WhitePointXy;
            var (red, green, blue) = encoding.PrimariesXy;
            return new JpegXlColorEncoding
            {
                HasIccProfile = encoding.WantIcc,
                ColorSpace = (JpegXlColorSpace)encoding.ColorSpace,
                WhitePoint = (JpegXlWhitePoint)encoding.WhitePoint,
                WhitePointXy = new PointD(white.X, white.Y),
                Primaries = (JpegXlPrimaries)encoding.Primaries,
                Red = new PointD(red.X, red.Y),
                Green = new PointD(green.X, green.Y),
                Blue = new PointD(blue.X, blue.Y),
                TransferFunction = (JpegXlTransferFunction)encoding.Transfer,
                Gamma = encoding.Transfer == JxlTransfer.Gamma ? encoding.GammaValue : 0,
                RenderingIntent = (JpegXlRenderingIntent)encoding.RenderingIntent,
            };
        }

        private static JpegXlExtraChannelInfo Public(JxlExtraChannelInfo channel) =>
            new()
            {
                Type = (JpegXlExtraChannelType)channel.Type,
                Name = channel.Name,
                BitsPerSample = (int)channel.BitDepth.BitsPerSample,
                ExponentBitsPerSample = (int)channel.BitDepth.ExponentBitsPerSample,
                DimensionShift = channel.DimShift,
                AlphaPremultiplied = channel.Type == JxlExtraChannelType.Alpha && channel.AlphaAssociated,
                SpotColor = channel.Type == JxlExtraChannelType.SpotColor ? channel.SpotColor : [],
                CfaChannel = channel.Type == JxlExtraChannelType.Cfa ? (int)channel.CfaChannel : 0,
            };
    }
}

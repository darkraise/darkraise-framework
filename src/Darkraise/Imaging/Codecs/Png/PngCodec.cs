using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>
/// The PNG codec: identifies and decodes PNG images into their native pixel format, and APNG animations as composited
/// frames; encodes one frame as a PNG and several as an APNG, in the colour type, bit depth and interlace
/// <see cref="PngEncoderOptions"/> ask for (the smallest lossless form by default), with the ICC profile, EXIF and XMP
/// of <see cref="EncoderOptions.Metadata"/>.
/// </summary>
/// <remarks>
/// Encoding writes the ICC profile as <c>iCCP</c> (named <c>ICC Profile</c>, deflated), EXIF as <c>eXIf</c> with tag
/// 0x0112 set to frame 0's orientation, and XMP as an uncompressed <c>iTXt</c> keyed <c>XML:com.adobe.xmp</c>, all
/// before the palette and the image data. IPTC has no PNG chunk and is not written.
/// <para>
/// Decoding keeps the first <c>iCCP</c>, the first <c>eXIf</c> and the first XMP <c>iTXt</c>, and charges them together
/// to <see cref="DecodeLimits.MaxMetadataBytes"/>: each is charged its stored length before its body is allocated, and a
/// compressed one again for whatever its inflated size adds, checked before the inflate buffer grows, so a chunk costs
/// the larger of its stored and inflated size. A text chunk with any other keyword is never allocated. Going over the
/// limit refuses the file with <see cref="ImageLimitExceededException"/>. The orientation reported is tag 0x0112 of the
/// <c>eXIf</c> chunk's first IFD, or 1 without one.
/// </para>
/// </remarks>
public sealed class PngCodec : IImageCodec, IPushEncodingCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public PngCodec() { }

    internal const int BandRows = 256;

    private const int IdatChunkBytes = 1024 * 1024;

    private static readonly PixelFormat[] EncodableFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    // Deflate cannot expand by more than 258 bytes per 2 bits, which is 1032 to 1.
    internal const int MaxDeflateRatio = 1032;

    private static readonly ImageFormatInfo Info = new("png", "PNG", ["image/png"], [".png"]);

    internal static readonly (int X0, int Y0, int Dx, int Dy)[] Adam7 =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodableFormats;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 8;

    // For a container that has its own metadata: Decode reads no iCCP, eXIf or iTXt chunk, so it neither inflates them
    // nor holds them to MaxMetadataBytes.
    internal bool SkipsMetadata { get; init; }

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= PngChunkReader.Signature.Length
        && header[..PngChunkReader.Signature.Length].SequenceEqual(PngChunkReader.Signature);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngChunkReader.Read(source, limits, cancellationToken);
        limits.CheckImage(png.Header.Width, png.Header.Height);
        return Describe(png);
    }

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        var png = Open(source, request, cancellationToken);
        if (png.Animation is not null)
            return PngAnimationDecoder.DecodeFrames(
                source,
                png,
                request,
                new OneFrameSink(sink),
                request.Frame,
                cancellationToken
            );
        return DecodeStill(source, png, request, sink, cancellationToken);
    }

    /// <inheritdoc />
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        var png = Open(source, request, cancellationToken);
        if (png.Animation is { } animation)
            return PngAnimationDecoder.DecodeFrames(source, png, request, sink, animation.NumFrames - 1, cancellationToken);
        var canvas = new RectI(0, 0, png.Header.Width, png.Header.Height);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, canvas) : canvas;
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {png.Header.Width}x{png.Header.Height} canvas."
            );
        var pixels = sink.BeginFrame(0, TimeSpan.Zero);
        if (pixels is null)
            return Describe(png);
        return DecodeStill(source, png, request, extent == canvas ? pixels : new CroppingSink(pixels, extent), cancellationToken);
    }

    // Narrows a full-canvas decode to the frame contract's extent: the rows and columns outside it are dropped.
    private sealed class CroppingSink(IPixelSink inner, RectI extent) : IFormatChoosingSink
    {
        private int _pixelBytes;

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            inner is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, available) : native;

        public void Begin(ImageHeader header)
        {
            _pixelBytes = header.Format.BytesPerPixel(0);
            inner.Begin(header with { Extent = extent });
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int first = Math.Max(y, extent.Y);
            int end = Math.Min(y + rowCount, extent.Bottom);
            if (first >= end)
                return;
            int offset = ((first - y) * stride) + (extent.X * _pixelBytes);
            int length = ((end - first - 1) * stride) + (extent.Width * _pixelBytes);
            inner.WriteRows(plane, first - extent.Y, end - first, rows.Slice(offset, length), stride);
        }
    }

    // Reads the chunks and refuses a frame index at or past the frame count: 1 for a still image or a broken animation.
    private PngFile Open(IByteSource source, DecodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngChunkReader.Read(source, request.Limits, cancellationToken, SkipsMetadata);
        request.Limits.CheckImage(png.Header.Width, png.Header.Height);
        int frameCount = png.Animation?.NumFrames ?? 1;
        if (request.Frame >= frameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The PNG has {frameCount} frame(s); frame {request.Frame} does not exist."
            );
        }
        return png;
    }

    private static ImageInfo DecodeStill(
        IByteSource source,
        PngFile png,
        DecodeRequest request,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        var header = png.Header;
        long rawBytes = header.Interlaced ? InterlacedRawBytes(header) : header.Height * (1L + header.RowBytes(header.Width));
        if (rawBytes > request.Limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The PNG inflates to {rawBytes} bytes; the limit is {request.Limits.MaxDecompressedBytes}."
            );
        // Checked before the sink allocates for the declared size: deflate cannot expand data more than this.
        long compressedBytes = PngChunkReader.ImageSegments(png).Sum(segment => (long)segment.Length);
        if (compressedBytes < rawBytes / MaxDeflateRatio)
            throw new MalformedFileException("The PNG image data is too small for its declared size.");
        PngChunkReader.VerifyImageData(source, png, cancellationToken);
        if (PngChunkReader.ImageDataSetsPresetDictionary(source, png))
            throw new MalformedFileException("The PNG image data asks for a preset zlib dictionary, which PNG does not allow.");

        var rows = new PngNativeRows(header, png.Palette, png.Transparency);
        PixelFormat format = ChooseFormat(rows.Format, sink);
        sink.Begin(
            new ImageHeader(
                new SizeI(header.Width, header.Height),
                format,
                Orientation(png),
                png.IccProfile,
                new RectI(0, 0, header.Width, header.Height)
            )
        );
        try
        {
            using var zlib = new ZLibStream(
                new ImageDataStream(source, PngChunkReader.ImageSegments(png)),
                CompressionMode.Decompress
            );
            if (header.Interlaced)
                DecodeInterlaced(zlib, header, rows, format, sink, cancellationToken);
            else
                DecodeSequential(zlib, header, rows, format, sink, LastRow(request.Region, header.Height), cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new MalformedFileException("The PNG image data is truncated or corrupt.", ex);
        }
        return Describe(png);
    }

    /// <inheritdoc />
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
        var png = options as PngEncoderOptions ?? new PngEncoderOptions { Metadata = options.Metadata };
        int? count = frames switch
        {
            ICollection<EncodeFrame> collection => collection.Count,
            IReadOnlyCollection<EncodeFrame> collection => collection.Count,
            _ => null,
        };
        if (count == 1)
        {
            EncodeInPlace(frames, output, png, cancellationToken);
            return;
        }

        using PngFrameBuffer buffered = PngFrameBuffer.Pull(
            frames,
            f => CheckFormat(f, nameof(frames)),
            nameof(frames),
            cancellationToken
        );
        IReadOnlyList<PixelBuffer> pulled = buffered.Frames;
        var delays = new (ushort Num, ushort Den)[pulled.Count];
        for (int i = 0; i < delays.Length; i++)
            delays[i] = Delay(buffered.Delays[i], i, nameof(frames));
        EncodeAnimation? animation =
            pulled.Count > 1 ? new EncodeAnimation(delays, new RectI[pulled.Count], png.LoopCount) : null;
        PngForm form = PngImageWriter.Select(
            pulled,
            png.ColorType,
            png.BitDepth,
            out PngPalette? palette,
            out ushort[]? key,
            nameof(options),
            cancellationToken
        );
        if (animation is not null)
        {
            animation.Regions[0] = new RectI(0, 0, pulled[0].Width, pulled[0].Height);
            for (int i = 1; i < pulled.Count; i++)
                animation.Regions[i] = PngFrameBuffer.Changed(pulled[i - 1], pulled[i], cancellationToken);
        }
        WriteImage(pulled, animation, png.Metadata, form, palette, key, png.Interlace, output, cancellationToken);
    }

    IPushEncodeSession IPushEncodingCodec.BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new PngPushSession(
            output,
            options as PngEncoderOptions ?? new PngEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }

    // A sequence that says it holds one frame is written from the caller's buffer with no copy, so a second frame can
    // only be refused after the file is written.
    private static void EncodeInPlace(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        PngEncoderOptions png,
        CancellationToken cancellationToken
    )
    {
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        CheckFormat(buffer.Format, nameof(frames));
        Delay(frame.Current.Delay, 0, nameof(frames));
        PngForm form = PngImageWriter.Select(
            [buffer],
            png.ColorType,
            png.BitDepth,
            out PngPalette? palette,
            out ushort[]? key,
            "options",
            cancellationToken
        );
        WriteImage([buffer], null, png.Metadata, form, palette, key, png.Interlace, output, cancellationToken);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
        {
            throw new ArgumentException(
                "The frames reported a count of 1 but held a second frame; the first was written as a still PNG.",
                nameof(frames)
            );
        }
    }

    internal static void CheckFormat(PixelFormat format, string paramName)
    {
        if (Array.IndexOf(EncodableFormats, format) < 0)
        {
            throw new ArgumentException($"PNG encodes {string.Join(", ", EncodableFormats)}, not {format}.", paramName);
        }
    }

    // Whole milliseconds, truncated, over 1000 while they fit in 16 bits, else whole seconds over 1.
    internal static (ushort Num, ushort Den) Delay(TimeSpan delay, int index, string paramName)
    {
        if (delay < TimeSpan.Zero)
            throw new ArgumentException($"Frame {index}'s delay of {delay} is negative.", paramName);
        long ms = delay.Ticks / TimeSpan.TicksPerMillisecond;
        if (ms <= ushort.MaxValue)
            return ((ushort)ms, 1000);
        long seconds = delay.Ticks / TimeSpan.TicksPerSecond;
        if (seconds > ushort.MaxValue)
        {
            throw new ArgumentException(
                $"Frame {index}'s delay of {delay} is over the {ushort.MaxValue} seconds an APNG frame can hold.",
                paramName
            );
        }
        return ((ushort)seconds, 1);
    }

    // Each frame's delay and its region of the canvas, frame 0's being the whole image.
    private sealed record EncodeAnimation((ushort Num, ushort Den)[] Delays, RectI[] Regions, int LoopCount);

    // Today's filter choice, deflate level and 1 MiB IDAT split, so the input's own form writes today's bytes exactly.
    // An animation writes frame 0 as the IDAT image and each later frame's changed region as fdAT, with dispose NONE
    // and blend SOURCE, so each composited frame equals its input.
    private static void WriteImage(
        IReadOnlyList<PixelBuffer> frames,
        EncodeAnimation? animation,
        ImageMetadata? metadata,
        PngForm form,
        PngPalette? palette,
        ushort[]? key,
        bool interlace,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        PixelBuffer first = frames[0];
        WriteHead(
            output,
            first,
            form,
            interlace,
            animation is null ? null : (frames.Count, animation.LoopCount),
            metadata,
            palette,
            key
        );
        var writer = new PngImageWriter(form, first.Format, palette);
        int sequence = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            if (animation is not null)
                WriteFctl(output, sequence++, animation.Regions[i], animation.Delays[i]);
            if (i == 0)
            {
                WriteIdat(output, writer, first, interlace, cancellationToken);
            }
            else
            {
                using PixelBuffer region = PngFrameBuffer.Crop(frames[i], animation!.Regions[i]);
                sequence = WriteFdat(output, writer, region, interlace, sequence, cancellationToken);
            }
        }
        WriteChunk(output, "IEND"u8, []);
    }

    // The acTL chunk's offset from the signature's first byte: it follows the signature and IHDR.
    internal const int ActlOffset = 8 + 12 + 13;

    // The signature, IHDR, an acTL of (Frames, Loops) when animation is set, the metadata and the palette or key.
    internal static void WriteHead(
        Stream output,
        PixelBuffer first,
        PngForm form,
        bool interlace,
        (int Frames, int Loops)? animation,
        ImageMetadata? metadata,
        PngPalette? palette,
        ushort[]? key
    )
    {
        output.Write(PngChunkReader.Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, first.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], first.Height);
        ihdr[8] = (byte)form.BitDepth;
        ihdr[9] = (byte)form.ColorType;
        ihdr[12] = interlace ? (byte)1 : (byte)0;
        WriteChunk(output, "IHDR"u8, ihdr);
        if (animation is { } sequence)
        {
            Span<byte> actl = stackalloc byte[8];
            BinaryPrimitives.WriteInt32BigEndian(actl, sequence.Frames);
            BinaryPrimitives.WriteInt32BigEndian(actl[4..], sequence.Loops);
            WriteChunk(output, "acTL"u8, actl);
        }
        WriteMetadata(output, metadata, first.Orientation);
        if (palette is not null)
        {
            var plte = new byte[palette.Entries.Length * 3];
            for (int i = 0; i < palette.Entries.Length; i++)
            {
                uint entry = palette.Entries[i];
                plte[i * 3] = (byte)(entry >> 24);
                plte[(i * 3) + 1] = (byte)(entry >> 16);
                plte[(i * 3) + 2] = (byte)(entry >> 8);
            }
            WriteChunk(output, "PLTE"u8, plte);
            if (palette.TransparentCount > 0)
            {
                var alpha = new byte[palette.TransparentCount];
                for (int i = 0; i < alpha.Length; i++)
                    alpha[i] = (byte)palette.Entries[i];
                WriteChunk(output, "tRNS"u8, alpha);
            }
        }
        if (form.Key)
            WriteChunk(output, "tRNS"u8, PngImageWriter.KeyChunk(form, key!, PngImageWriter.SampleDepth(first.Format)));
    }

    internal static void WriteIdat(
        Stream output,
        PngImageWriter writer,
        PixelBuffer image,
        bool interlace,
        CancellationToken cancellationToken
    )
    {
        using var idat = new IdatStream(output);
        using var zlib = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true);
        writer.Write(image, zlib, interlace, cancellationToken);
    }

    // Writes a frame's region as fdAT chunks numbered from sequence; returns the next sequence number.
    internal static int WriteFdat(
        Stream output,
        PngImageWriter writer,
        PixelBuffer region,
        bool interlace,
        int sequence,
        CancellationToken cancellationToken
    )
    {
        int next = sequence;
        using (var fdat = new IdatStream(output, () => next++))
        using (var zlib = new ZLibStream(fdat, CompressionLevel.Optimal, leaveOpen: true))
            writer.Write(region, zlib, interlace, cancellationToken);
        return next;
    }

    // Written in this order: iCCP, eXIf stamped with frame 0's orientation, then the XMP iTXt, uncompressed.
    private static void WriteMetadata(Stream output, ImageMetadata? metadata, int orientation)
    {
        if (metadata?.IccProfile is { } icc)
        {
            using var body = new MemoryStream();
            body.Write("ICC Profile\0\0"u8);
            using (var zlib = new ZLibStream(body, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(icc);
            WriteChunk(output, "iCCP"u8, body.GetBuffer().AsSpan(0, (int)body.Length));
        }
        if (ExifOrientation.Stamp(metadata?.Exif, orientation) is { Length: > 0 } exif)
            WriteChunk(output, "eXIf"u8, exif);
        if (metadata?.Xmp is { } xmp)
        {
            // Keyword, then compression flag and method 0, an empty language tag and an empty translated keyword.
            WriteChunk(output, "iTXt"u8, [.. XmpKeyword, 0, 0, 0, 0, 0, .. xmp]);
        }
    }

    private static ReadOnlySpan<byte> XmpKeyword => "XML:com.adobe.xmp"u8;

    internal static void WriteFctl(Stream output, int sequence, RectI region, (ushort Num, ushort Den) delay)
    {
        Span<byte> fctl = stackalloc byte[26];
        BinaryPrimitives.WriteInt32BigEndian(fctl, sequence);
        BinaryPrimitives.WriteInt32BigEndian(fctl[4..], region.Width);
        BinaryPrimitives.WriteInt32BigEndian(fctl[8..], region.Height);
        BinaryPrimitives.WriteInt32BigEndian(fctl[12..], region.X);
        BinaryPrimitives.WriteInt32BigEndian(fctl[16..], region.Y);
        BinaryPrimitives.WriteUInt16BigEndian(fctl[20..], delay.Num);
        BinaryPrimitives.WriteUInt16BigEndian(fctl[22..], delay.Den);
        // fctl[24] dispose NONE and fctl[25] blend SOURCE are both 0.
        WriteChunk(output, "fcTL"u8, fctl);
    }

    internal static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Compute(type, data));
        output.Write(word);
    }

    // Besides its native format, a PNG can write the matching Bgra format directly, in the same pass that unpacks the
    // row, so a converting sink downstream passes the rows through instead of converting the image a second time.
    private static PixelFormat ChooseFormat(PixelFormat native, IPixelSink sink)
    {
        if (sink is not IFormatChoosingSink chooser)
            return native;
        PixelFormat bgra = native.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        return chooser.ChooseFormat(native, [native, bgra]) == bgra ? bgra : native;
    }

    private static void Emit(PngNativeRows rows, PixelFormat format, ReadOnlySpan<byte> row, int width, Span<byte> destination)
    {
        if (format == rows.Format)
            rows.Unpack(row, width, destination);
        else
            rows.UnpackBgra(row, width, destination);
    }

    // A region's rows end at its bottom edge, so a non-interlaced decode inflates no band past the one holding it.
    private static int LastRow(RectI? region, int height) => region is { } r ? Math.Clamp(r.Bottom, 0, height) : height;

    internal static ImageInfo Describe(PngFile png) =>
        new()
        {
            FormatId = Info.Id,
            Width = png.Header.Width,
            Height = png.Header.Height,
            PixelFormat = png.Animation is null
                ? PngNativeRows.NativeFormat(png.Header, png.Transparency)
                : CanvasFormat(PngNativeRows.NativeFormat(png.Header, png.Transparency)),
            BitsPerSample = png.Header.BitDepth,
            FrameCount = png.Animation?.NumFrames ?? 1,
            Animation = png.Animation is { } animation
                ? new AnimationInfo
                {
                    LoopCount = animation.NumPlays,
                    FrameDelays =
                    [
                        .. animation.Frames.Select(f => TimeSpan.FromTicks(AnimationInfo.TicksFrom(f.DelayNum, f.DelayDen))),
                    ],
                }
                : null,
            Warnings = png.AnimationWarning is { } warning ? [warning] : [],
            Orientation = Orientation(png),
            IccProfile = png.IccProfile,
            Exif = png.Exif,
            Xmp = png.Xmp,
        };

    internal static int Orientation(PngFile png) => png.Exif is null ? 1 : ExifOrientation.Read(png.Exif);

    // An animation composites onto a canvas with alpha at the file's depth, since a frame's transparent pixels can
    // leave any canvas pixel transparent.
    internal static PixelFormat CanvasFormat(PixelFormat native) =>
        native == PixelFormat.Gray8 ? PixelFormat.GrayAlpha8
        : native == PixelFormat.Gray16 ? PixelFormat.GrayAlpha16
        : native == PixelFormat.Rgb8 ? PixelFormat.Rgba8
        : native == PixelFormat.Rgb16 ? PixelFormat.Rgba16
        : native;

    internal static void DecodeSequential(
        Stream zlib,
        PngHeader header,
        PngNativeRows rows,
        PixelFormat format,
        IPixelSink sink,
        int endRow,
        CancellationToken cancellationToken
    )
    {
        int rowBytes = header.RowBytes(header.Width);
        int stride = format.MinStride(0, header.Width);
        byte[] current = CodecBuffers.Rent(rowBytes);
        byte[] previous = CodecBuffers.Rent(rowBytes);
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Array.Clear(previous, 0, rowBytes);
            Span<byte> filter = stackalloc byte[1];
            for (int bandY = 0; bandY < endRow; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    Emit(rows, format, row, header.Width, band.AsSpan(r * stride, stride));
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(0, bandY, count, band.AsSpan(0, count * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(current);
            CodecBuffers.Return(previous);
            CodecBuffers.Return(band);
        }
    }

    // Passes 1 to 6 start on even rows and step by even amounts, and pass 7 is every odd row at full width.
    // So passes 1 to 6 scatter into a buffer of the even rows alone, half the image, which they cover
    // exactly once (it needs no clearing), and pass 7 then streams top-down: each band copies its even rows
    // from that buffer and inflates its odd rows in place, so no buffer ever holds the whole image. An image
    // one row tall has no pass 7, and the same loop flushes the even rows on their own. The even-row buffer
    // is allocated whole, so Decode refuses a header that declares far more rows than the compressed data could
    // ever hold before it gets here.
    internal static void DecodeInterlaced(
        Stream zlib,
        PngHeader header,
        PngNativeRows rows,
        PixelFormat format,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        int bpp = format.BytesPerPixel(0);
        int stride = format.MinStride(0, header.Width);
        int evenRowCount = (header.Height + 1) / 2;
        long evenBytes = (long)stride * evenRowCount;
        if (evenBytes > Array.MaxLength)
            throw new ImageLimitExceededException($"The PNG's even rows need {evenBytes} bytes, more than one buffer can hold.");
        byte[] evenRows = CodecBuffers.Allocate((int)evenBytes);
        int maxRowBytes = header.RowBytes(header.Width);
        byte[] current = CodecBuffers.Rent(maxRowBytes);
        byte[] previous = CodecBuffers.Rent(maxRowBytes);
        byte[] unpacked = CodecBuffers.Rent(stride);
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Span<byte> filter = stackalloc byte[1];
            for (int pass = 0; pass < Adam7.Length - 1; pass++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (x0, y0, dx, dy) = Adam7[pass];
                int passWidth = header.Width > x0 ? (header.Width - x0 + dx - 1) / dx : 0;
                int passHeight = header.Height > y0 ? (header.Height - y0 + dy - 1) / dy : 0;
                if (passWidth == 0 || passHeight == 0)
                    continue;
                int rowBytes = header.RowBytes(passWidth);
                Array.Clear(previous, 0, rowBytes);
                for (int r = 0; r < passHeight; r++)
                {
                    if (r % BandRows == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    Emit(rows, format, row, passWidth, unpacked);
                    int evenRow = (y0 + (r * dy)) / 2;
                    for (int i = 0; i < passWidth; i++)
                        unpacked.AsSpan(i * bpp, bpp).CopyTo(evenRows.AsSpan((evenRow * stride) + ((x0 + (i * dx)) * bpp), bpp));
                    (current, previous) = (previous, current);
                }
            }

            Array.Clear(previous, 0, maxRowBytes);
            for (int bandY = 0; bandY < header.Height; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    int y = bandY + r;
                    var target = band.AsSpan(r * stride, stride);
                    if ((y & 1) == 0)
                    {
                        evenRows.AsSpan(y / 2 * stride, stride).CopyTo(target);
                        continue;
                    }
                    var row = current.AsSpan(0, maxRowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, maxRowBytes), header.FilterUnit);
                    Emit(rows, format, row, header.Width, target);
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(0, bandY, count, band.AsSpan(0, count * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(current);
            CodecBuffers.Return(previous);
            CodecBuffers.Return(unpacked);
            CodecBuffers.Return(band);
        }
    }

    internal static long InterlacedRawBytes(PngHeader header)
    {
        long total = 0;
        foreach (var (x0, y0, dx, dy) in Adam7)
        {
            int passWidth = header.Width > x0 ? (header.Width - x0 + dx - 1) / dx : 0;
            int passHeight = header.Height > y0 ? (header.Height - y0 + dy - 1) / dy : 0;
            if (passWidth > 0 && passHeight > 0)
                total += passHeight * (1L + header.RowBytes(passWidth));
        }
        return total;
    }

    // The IDAT payloads in file order, read through ReadAt as the one zlib stream they form together.
    internal sealed class ImageDataStream(IByteSource source, IEnumerable<(long Offset, int Length)> segments) : Stream
    {
        private readonly IEnumerator<(long Offset, int Length)> _segments = segments.GetEnumerator();
        private bool _started;
        private bool _done;
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer)
        {
            while (!_done)
            {
                if (!_started)
                {
                    _started = true;
                    _done = !_segments.MoveNext();
                    continue;
                }
                var (offset, length) = _segments.Current;
                int remaining = length - _offset;
                if (remaining == 0)
                {
                    _done = !_segments.MoveNext();
                    _offset = 0;
                    continue;
                }
                int n = source.ReadAt(offset + _offset, buffer[..Math.Min(remaining, buffer.Length)]);
                if (n == 0)
                    throw new EndOfStreamException("The PNG image data ends inside a chunk.");
                _offset += n;
                return n;
            }
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _segments.Dispose();
            base.Dispose(disposing);
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // Decode delivers only the requested frame, the one frame the decoder begins.
    private sealed class OneFrameSink(IPixelSink sink) : IFrameSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => sink;
    }

    // Gathers the zlib stream into IDAT chunks of IdatChunkBytes, the last one shorter, written as each fills; with a
    // sequence source, into fdAT chunks of as much data, each led by its sequence number.
    private sealed class IdatStream(Stream output, Func<int>? nextSequence = null) : Stream
    {
        private readonly int _prefix = nextSequence is null ? 0 : 4;
        private readonly byte[] _buffer = CodecBuffers.Rent(IdatChunkBytes + (nextSequence is null ? 0 : 4));
        private int _length;
        private bool _disposed;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                int n = Math.Min(IdatChunkBytes - _length, buffer.Length);
                buffer[..n].CopyTo(_buffer.AsSpan(_prefix + _length));
                _length += n;
                buffer = buffer[n..];
                if (_length == IdatChunkBytes)
                    Emit();
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing && _length > 0)
                    Emit();
                CodecBuffers.Return(_buffer);
            }
            base.Dispose(disposing);
        }

        private void Emit()
        {
            if (nextSequence is null)
            {
                WriteChunk(output, "IDAT"u8, _buffer.AsSpan(0, _length));
            }
            else
            {
                BinaryPrimitives.WriteInt32BigEndian(_buffer, nextSequence());
                WriteChunk(output, "fdAT"u8, _buffer.AsSpan(0, _prefix + _length));
            }
            _length = 0;
        }
    }
}

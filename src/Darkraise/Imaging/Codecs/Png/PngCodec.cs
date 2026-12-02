using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>
/// The PNG codec: identifies and decodes PNG images into their native pixel format, and encodes one RGBA frame at 8 or 16
/// bits with no ancillary chunks.
/// </summary>
/// <remarks>
/// Decoding keeps the first <c>iCCP</c>, the first <c>eXIf</c> and the first XMP <c>iTXt</c>, and charges them together
/// to <see cref="DecodeLimits.MaxMetadataBytes"/>: each is charged its stored length before its body is allocated, and a
/// compressed one again for whatever its inflated size adds, checked before the inflate buffer grows, so a chunk costs
/// the larger of its stored and inflated size. A text chunk with any other keyword is never allocated. Going over the
/// limit refuses the file with <see cref="ImageLimitExceededException"/>. The orientation reported is tag 0x0112 of the
/// <c>eXIf</c> chunk's first IFD, or 1 without one.
/// </remarks>
public sealed class PngCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public PngCodec() { }

    internal const int BandRows = 256;

    private const int IdatChunkBytes = 1024 * 1024;

    private static readonly PixelFormat[] EncodableFormats =
    [
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    // Deflate cannot expand by more than 258 bytes per 2 bits, which is 1032 to 1.
    internal const int MaxDeflateRatio = 1032;

    private static readonly ImageFormatInfo Info = new("png", "PNG", ["image/png"], [".png"]);

    private static readonly (int X0, int Y0, int Dx, int Dy)[] Adam7 =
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
        CodecCapabilities.Decode | CodecCapabilities.Encode | CodecCapabilities.MultiFrameDecode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodableFormats;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 8;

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
        var pixels = sink.BeginFrame(0, TimeSpan.Zero);
        return pixels is null ? Describe(png) : DecodeStill(source, png, request, pixels, cancellationToken);
    }

    // Reads the chunks and refuses a frame index at or past the frame count: 1 for a still image or a broken animation.
    private static PngFile Open(IByteSource source, DecodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngChunkReader.Read(source, request.Limits, cancellationToken);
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
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(EncodableFormats, buffer.Format) < 0)
        {
            throw new ArgumentException(
                $"PNG encodes {string.Join(", ", EncodableFormats)}, not {buffer.Format}.",
                nameof(frames)
            );
        }

        WriteImage(buffer, output, cancellationToken);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("PNG encodes a single frame.", nameof(frames));
    }

    // Today's encoder's filter choice, deflate level and 1 MiB IDAT split, so the bytes match it exactly.
    private static void WriteImage(PixelBuffer buffer, Stream output, CancellationToken cancellationToken)
    {
        PixelFormat format = buffer.Format;
        bool wide = format.SampleType == SampleType.UInt16;
        bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
        int width = buffer.Width;
        int bpp = format.BytesPerPixel(0);
        int rowBytes = format.MinStride(0, width);

        output.Write(PngChunkReader.Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], buffer.Height);
        ihdr[8] = (byte)(wide ? 16 : 8);
        ihdr[9] = (byte)PngColorType.Rgba;
        WriteChunk(output, "IHDR"u8, ihdr);

        byte[] rgba = CodecBuffers.Rent(rowBytes);
        byte[] previous = CodecBuffers.Rent(rowBytes);
        byte[] filtered = CodecBuffers.Rent(rowBytes + 1);
        byte[] scratch = CodecBuffers.Rent(rowBytes);
        try
        {
            Array.Clear(previous, 0, rowBytes);
            using (var idat = new IdatStream(output))
            using (var zlib = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true))
            {
                for (int y = 0; y < buffer.Height; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ToPngOrder(buffer.GetRow(0, y), rgba.AsSpan(0, rowBytes), wide, bgr);
                    PngFilters.FilterBest(
                        rgba.AsSpan(0, rowBytes),
                        previous.AsSpan(0, rowBytes),
                        bpp,
                        filtered.AsSpan(0, rowBytes + 1),
                        scratch.AsSpan(0, rowBytes)
                    );
                    zlib.Write(filtered, 0, rowBytes + 1);
                    (rgba, previous) = (previous, rgba);
                }
            }
        }
        finally
        {
            CodecBuffers.Return(rgba);
            CodecBuffers.Return(previous);
            CodecBuffers.Return(filtered);
            CodecBuffers.Return(scratch);
        }
        WriteChunk(output, "IEND"u8, []);
    }

    // Host-order samples in R, G, B, A or B, G, R, A; big-endian R, G, B, A out.
    private static void ToPngOrder(ReadOnlySpan<byte> source, Span<byte> destination, bool wide, bool bgr)
    {
        int sampleBytes = wide ? 2 : 1;
        int pixelBytes = 4 * sampleBytes;
        for (int i = 0; i < source.Length; i += pixelBytes)
        {
            for (int channel = 0; channel < 4; channel++)
            {
                int from = bgr && channel < 3 ? 2 - channel : channel;
                int s = i + (from * sampleBytes);
                int d = i + (channel * sampleBytes);
                if (wide)
                    BinaryPrimitives.WriteUInt16BigEndian(destination[d..], BitConverter.ToUInt16(source[s..]));
                else
                    destination[d] = source[s];
            }
        }
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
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

    // Decision 8: an animation composites onto a canvas with alpha at the file's depth.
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

    // Gathers the zlib stream into IDAT chunks of IdatChunkBytes, the last one shorter, written as each fills.
    private sealed class IdatStream(Stream output) : Stream
    {
        private readonly byte[] _buffer = CodecBuffers.Rent(IdatChunkBytes);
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
                buffer[..n].CopyTo(_buffer.AsSpan(_length));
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
            WriteChunk(output, "IDAT"u8, _buffer.AsSpan(0, _length));
            _length = 0;
        }
    }
}

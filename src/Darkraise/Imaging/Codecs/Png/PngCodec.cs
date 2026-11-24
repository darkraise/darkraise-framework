using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Png;

/// <summary>The PNG codec: identifies and decodes PNG images into their native pixel format.</summary>
public sealed class PngCodec : IImageCodec
{
    private const int BandRows = 256;

    // Deflate cannot expand by more than 258 bytes per 2 bits, which is 1032 to 1.
    private const int MaxDeflateRatio = 1032;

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
    public CodecCapabilities Capabilities => CodecCapabilities.Decode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 8;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= PngChunkReader.Signature.Length && header[..PngChunkReader.Signature.Length].SequenceEqual(PngChunkReader.Signature);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngChunkReader.Read(source, readImageData: false);
        limits.CheckImage(png.Header.Width, png.Header.Height);
        return Describe(png);
    }

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngChunkReader.Read(source, readImageData: true);
        var header = png.Header;
        request.Limits.CheckImage(header.Width, header.Height);
        long rawBytes = header.Interlaced ? InterlacedRawBytes(header) : header.Height * (1L + header.RowBytes(header.Width));
        if (rawBytes > request.Limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The PNG inflates to {rawBytes} bytes; the limit is {request.Limits.MaxDecompressedBytes}."
            );

        var rows = new PngNativeRows(header, png.Palette, png.Transparency);
        PixelFormat format = ChooseFormat(rows.Format, sink);
        sink.Begin(
            new ImageHeader(
                new SizeI(header.Width, header.Height),
                format,
                1,
                png.IccProfile,
                new RectI(0, 0, header.Width, header.Height)
            )
        );
        try
        {
            using var zlib = new ZLibStream(new ImageDataStream(source, png.ImageData), CompressionMode.Decompress);
            if (header.Interlaced)
                DecodeInterlaced(zlib, header, rows, format, sink, png.ImageData.Sum(segment => (long)segment.Length), cancellationToken);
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
    public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The PNG codec does not encode.");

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

    private static ImageInfo Describe(PngFile png) =>
        new()
        {
            FormatId = Info.Id,
            Width = png.Header.Width,
            Height = png.Header.Height,
            PixelFormat = PngNativeRows.NativeFormat(png.Header, png.Transparency),
            BitsPerSample = png.Header.BitDepth,
            FrameCount = 1,
            IccProfile = png.IccProfile,
            Exif = png.Exif,
            Xmp = png.Xmp,
        };

    private static void DecodeSequential(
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
    // is allocated whole, so a header that declares far more rows than the compressed data could ever hold
    // is refused first.
    private static void DecodeInterlaced(
        Stream zlib,
        PngHeader header,
        PngNativeRows rows,
        PixelFormat format,
        IPixelSink sink,
        long compressedBytes,
        CancellationToken cancellationToken
    )
    {
        if (compressedBytes < InterlacedRawBytes(header) / MaxDeflateRatio)
            throw new MalformedFileException("The PNG image data is too small for its declared size.");
        int bpp = format.BytesPerPixel(0);
        int stride = format.MinStride(0, header.Width);
        int evenRowCount = (header.Height + 1) / 2;
        byte[] evenRows = CodecBuffers.Allocate(checked(stride * evenRowCount));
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

    private static long InterlacedRawBytes(PngHeader header)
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
    private sealed class ImageDataStream(IByteSource source, IReadOnlyList<(long Offset, int Length)> segments) : Stream
    {
        private int _segment;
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
            while (_segment < segments.Count)
            {
                var (offset, length) = segments[_segment];
                int remaining = length - _offset;
                if (remaining == 0)
                {
                    _segment++;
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

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

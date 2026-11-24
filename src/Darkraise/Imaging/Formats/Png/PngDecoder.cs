using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Png;

internal readonly record struct PngDecodeResult(byte[]? IccProfile, MetadataBlocks Blocks);

// Decodes a PNG's default image into a sink. The sink checks the declared size against DocumentLimits in
// Begin, before anything is allocated, and the decoder never inflates more than the rows it expects.
internal static class PngDecoder
{
    private const int BandRows = TileFormat.TileSize;

    // Deflate cannot expand by more than 258 bytes per 2 bits, which is 1032 to 1.
    private const int MaxDeflateRatio = 1032;

    // Told the length of every buffer the decoder allocates or rents, on this thread only, so a test can bound
    // the largest one: allocation counters report a total, not a peak, and a sink never sees the buffers.
    [ThreadStatic]
    internal static Action<int>? BufferAcquiredForTests;

    private static byte[] Rent(int length)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        BufferAcquiredForTests?.Invoke(buffer.Length);
        return buffer;
    }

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

    public static PngDecodeResult Decode(ReadOnlyMemory<byte> file, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        using var source = ByteSource.FromMemory(file);
        var png = PngChunkReader.Read(source, readImageData: true);
        var header = png.Header;
        var converter = new PngRowConverter(header, png.Palette, png.Transparency);
        sink.Begin(new SizeI(header.Width, header.Height), converter.OutputFormat);
        try
        {
            using var zlib = new ZLibStream(new SegmentStream(source, png.ImageData), CompressionMode.Decompress);
            if (header.Interlaced)
                DecodeInterlaced(zlib, header, converter, sink, png.ImageData.Sum(segment => (long)segment.Length), ct);
            else
                DecodeSequential(zlib, header, converter, sink, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new MalformedFileException("The PNG image data is truncated or corrupt.", ex);
        }
        return new PngDecodeResult(png.IccProfile, new MetadataBlocks(png.Exif, png.Xmp));
    }

    private static void DecodeSequential(
        Stream zlib,
        PngHeader header,
        PngRowConverter converter,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int rowBytes = header.RowBytes(header.Width);
        int stride = header.Width * converter.OutputFormat.BytesPerPixel;
        byte[] current = Rent(rowBytes);
        byte[] previous = Rent(rowBytes);
        byte[] band = Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Array.Clear(previous, 0, rowBytes);
            Span<byte> filter = stackalloc byte[1];
            for (int bandY = 0; bandY < header.Height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < rows; r++)
                {
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    converter.Convert(row, header.Width, band.AsSpan(r * stride, stride));
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(previous);
            ArrayPool<byte>.Shared.Return(band);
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
        PngRowConverter converter,
        IRasterSink sink,
        long compressedBytes,
        CancellationToken ct
    )
    {
        if (compressedBytes < InterlacedRawBytes(header) / MaxDeflateRatio)
            throw new MalformedFileException("The PNG image data is too small for its declared size.");
        int bpp = converter.OutputFormat.BytesPerPixel;
        int stride = header.Width * bpp;
        int evenRowCount = (header.Height + 1) / 2;
        byte[] evenRows = GC.AllocateUninitializedArray<byte>(checked(stride * evenRowCount));
        BufferAcquiredForTests?.Invoke(evenRows.Length);
        int maxRowBytes = header.RowBytes(header.Width);
        byte[] current = Rent(maxRowBytes);
        byte[] previous = Rent(maxRowBytes);
        byte[] converted = Rent(stride);
        byte[] band = Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Span<byte> filter = stackalloc byte[1];
            for (int pass = 0; pass < Adam7.Length - 1; pass++)
            {
                ct.ThrowIfCancellationRequested();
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
                    converter.Convert(row, passWidth, converted);
                    int evenRow = (y0 + (r * dy)) / 2;
                    for (int i = 0; i < passWidth; i++)
                        converted.AsSpan(i * bpp, bpp).CopyTo(evenRows.AsSpan((evenRow * stride) + ((x0 + (i * dx)) * bpp), bpp));
                    (current, previous) = (previous, current);
                }
            }

            Array.Clear(previous, 0, maxRowBytes);
            for (int bandY = 0; bandY < header.Height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < rows; r++)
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
                    converter.Convert(row, header.Width, target);
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(previous);
            ArrayPool<byte>.Shared.Return(converted);
            ArrayPool<byte>.Shared.Return(band);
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

    // The IDAT payloads in file order, read as the one zlib stream they form together.
    private sealed class SegmentStream(IByteSource source, IReadOnlyList<(long Offset, int Length)> segments) : Stream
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

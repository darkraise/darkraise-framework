using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Bmp;

// The channel rules: a channel narrower than 8 bits widens by bit replication and a wider one keeps its top 8 bits,
// 32-bit BI_RGB ignores the fourth byte, alpha counts for BI_ALPHABITFIELDS and for BI_BITFIELDS with an alpha mask in
// a 56, 108 or 124-byte header, and a pixel nothing paints (an index past the palette, an RLE gap) is opaque black.
/// <summary>The BMP codec: identifies and decodes BMP images as straight <see cref="PixelFormat.Bgra8"/>.</summary>
public sealed class BmpCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public BmpCodec() { }

    private const int BandRows = 256;
    private const uint OpaqueBlack = 0xFF000000u;

    // Every header, mask and palette read ends before byte 1162 (a 124-byte header and 256 four-byte entries), so a
    // prefix this long answers each of them, and each truncation check, exactly as the whole file would.
    private const int HeadBytes = 2048;

    private static readonly ImageFormatInfo Info = new("bmp", "BMP", ["image/bmp"], [".bmp", ".dib"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 2;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => header.Length >= 2 && header[0] == (byte)'B' && header[1] == (byte)'M';

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        return Describe(ReadHeader(source, limits));
    }

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        cancellationToken.ThrowIfCancellationRequested();
        BmpHeader bmp = ReadHeader(source, request.Limits);
        long limit = request.Limits.MaxDecompressedBytes;
        if ((long)bmp.Width * bmp.Height > limit / 4)
            throw new ImageLimitExceededException(
                $"The BMP decodes to four bytes for each of its {bmp.Width}x{bmp.Height} pixels; the limit is {limit} bytes."
            );
        long bandBytes = (long)bmp.Width * 4 * Math.Min(BandRows, bmp.Height);
        if (bandBytes > Array.MaxLength)
            throw new ImageLimitExceededException($"A band of the BMP needs {bandBytes} bytes, more than one buffer can hold.");
        long available = source.Length - bmp.PixelOffset;
        var header = new ImageHeader(
            new SizeI(bmp.Width, bmp.Height),
            PixelFormat.Bgra8,
            1,
            null,
            new RectI(0, 0, bmp.Width, bmp.Height)
        );

        if (bmp.Encoding is BmpEncoding.Rle8 or BmpEncoding.Rle4)
        {
            sink.Begin(header);
            DecodeRle(source, bmp, (int)Math.Min(available, Array.MaxLength), sink, cancellationToken);
            return Describe(bmp);
        }

        long stride = (((long)bmp.Width * bmp.BitCount) + 31) / 32 * 4;
        long needed = (stride * (bmp.Height - 1)) + (((long)bmp.Width * bmp.BitCount) + 7) / 8;
        if (needed > available)
            throw new MalformedFileException("The BMP pixel data is truncated.");

        sink.Begin(header);
        DecodeRows(source, bmp, (int)stride, sink, cancellationToken);
        return Describe(bmp);
    }

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The BMP codec does not encode.");

    private static ImageInfo Describe(BmpHeader bmp) =>
        new()
        {
            FormatId = Info.Id,
            Width = bmp.Width,
            Height = bmp.Height,
            PixelFormat = PixelFormat.Bgra8,
            BitsPerSample = StoredBitDepth(bmp),
            FrameCount = 1,
        };

    // A palette image reports its index depth; direct colour the widest of its red, green and blue masks.
    private static int StoredBitDepth(BmpHeader bmp)
    {
        if (bmp.BitCount <= 8)
            return bmp.BitCount;
        int widest = Math.Max(bmp.Masks.Red.Bits, Math.Max(bmp.Masks.Green.Bits, bmp.Masks.Blue.Bits));
        return widest == 0 ? 1 : widest;
    }

    private static BmpHeader ReadHeader(IByteSource source, DecodeLimits limits)
    {
        byte[] buffer = CodecBuffers.Rent(HeadBytes);
        try
        {
            int read = source.ReadAt(0, buffer.AsSpan(0, (int)Math.Min(source.Length, HeadBytes)));
            return BmpHeaderReader.Parse(buffer.AsSpan(0, read), source.Length, limits);
        }
        finally
        {
            CodecBuffers.Return(buffer);
        }
    }

    // Bottom-up files store the image's last row first, so each band's rows are one contiguous block read backwards.
    private static void DecodeRows(IByteSource source, BmpHeader bmp, int stride, IPixelSink sink, CancellationToken ct)
    {
        int width = bmp.Width;
        int height = bmp.Height;
        int outStride = width * 4;
        int bandRows = Math.Min(BandRows, height);
        byte[] input = CodecBuffers.Rent(stride * bandRows);
        byte[] band = CodecBuffers.Rent(outStride * bandRows);
        try
        {
            for (int bandY = 0; bandY < height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, height - bandY);
                int firstSourceRow = bmp.TopDown ? bandY : height - bandY - rows;
                long offset = bmp.PixelOffset + ((long)firstSourceRow * stride);
                int length = (int)Math.Min((long)rows * stride, source.Length - offset);
                int read = source.ReadAt(offset, input.AsSpan(0, length));
                if (read < length)
                    throw new MalformedFileException("The BMP pixel data is truncated.");
                for (int r = 0; r < rows; r++)
                {
                    int y = bandY + r;
                    int sourceRow = (bmp.TopDown ? y : height - 1 - y) - firstSourceRow;
                    var row = input.AsSpan(sourceRow * stride, Math.Min(stride, length - (sourceRow * stride)));
                    BmpRows.DecodeRow(row, band.AsSpan(r * outStride, outStride), in bmp);
                }
                sink.WriteRows(0, bandY, rows, band.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            CodecBuffers.Return(input);
            CodecBuffers.Return(band);
        }
    }

    // RLE coordinates count rows from the bottom, while the sink takes rows top-down, so a first pass over the
    // stream records where each band's commands start, and each band is then decoded alone: a stream of a few
    // bytes may legally cover the whole declared size, whose pixels are never buffered whole (the compressed stream
    // is, bounded by the input limit). Every pixel starts as
    // opaque black, so a delta jump or an early end of line or bitmap leaves the skipped pixels black; a write
    // outside the image is dropped, and a stream that ends early stops where it ends.
    private static void DecodeRle(IByteSource source, BmpHeader bmp, int length, IPixelSink sink, CancellationToken ct)
    {
        byte[] stream = CodecBuffers.Rent(length);
        try
        {
            int read = source.ReadAt(bmp.PixelOffset, stream.AsSpan(0, length));
            DecodeRle(stream.AsSpan(0, read), bmp.Width, bmp.Height, bmp.Encoding == BmpEncoding.Rle4, bmp.Palette, sink, ct);
        }
        finally
        {
            CodecBuffers.Return(stream);
        }
    }

    private static void DecodeRle(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        bool rle4,
        uint[] palette,
        IPixelSink sink,
        CancellationToken ct
    )
    {
        int bands = (height + BandRows - 1) / BandRows;
        var starts = new RleCursor[bands];
        var cursor = default(RleCursor);
        int next = bands - 1;
        do
        {
            while (next >= 0 && cursor.Y >= BandBottom(next, height))
                starts[next--] = cursor;
        } while (Step(data, ref cursor, rle4, palette, width, height, [], 0, 0));
        while (next >= 0)
            starts[next--] = cursor;

        int stride = width * 4;
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, height));
        try
        {
            for (int k = 0; k < bands; k++)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, height - (k * BandRows));
                var pixels = band.AsSpan(0, rows * stride);
                MemoryMarshal.Cast<byte, uint>(pixels).Fill(OpaqueBlack);
                int bottom = BandBottom(k, height);
                int top = bottom + rows;
                var c = starts[k];
                while (c.Y < top && Step(data, ref c, rle4, palette, width, height, pixels, bottom, top)) { }
                sink.WriteRows(0, k * BandRows, rows, pixels, stride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    // The lowest RLE row of the band that holds image rows [k * BandRows, k * BandRows + BandRows).
    private static int BandBottom(int k, int height) => height - Math.Min((k + 1) * BandRows, height);

    // Runs the command at the cursor, painting only RLE rows [bottom, top) into band; false once the stream or
    // the image has ended.
    private static bool Step(
        ReadOnlySpan<byte> data,
        ref RleCursor c,
        bool rle4,
        uint[] palette,
        int width,
        int height,
        Span<byte> band,
        int bottom,
        int top
    )
    {
        if (c.Pos + 1 >= data.Length || c.Y >= height)
            return false;
        int count = data[c.Pos];
        int value = data[c.Pos + 1];
        c.Pos += 2;
        bool painting = c.Y >= bottom && c.Y < top;
        if (count > 0)
        {
            if (painting)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = rle4 ? ((i & 1) == 0 ? value >> 4 : value & 0x0F) : value;
                    Put(band, width, top, c.X + i, c.Y, palette[index]);
                }
            }
            c.X += count;
            return true;
        }
        switch (value)
        {
            case 0:
                c.X = 0;
                c.Y++;
                break;
            case 1:
                c.Pos = data.Length;
                break;
            case 2:
                if (c.Pos + 1 >= data.Length)
                {
                    c.Pos = data.Length;
                    break;
                }
                c.X += data[c.Pos];
                c.Y += data[c.Pos + 1];
                c.Pos += 2;
                break;
            default:
                int bytes = rle4 ? (value + 1) / 2 : value;
                if (c.Pos + bytes > data.Length)
                {
                    c.Pos = data.Length;
                    break;
                }
                if (painting)
                {
                    for (int i = 0; i < value; i++)
                    {
                        int b = data[c.Pos + (rle4 ? i / 2 : i)];
                        int index = rle4 ? ((i & 1) == 0 ? b >> 4 : b & 0x0F) : b;
                        Put(band, width, top, c.X + i, c.Y, palette[index]);
                    }
                }
                c.X += value;
                c.Pos += bytes + (bytes & 1);
                break;
        }
        return true;
    }

    private static void Put(Span<byte> band, int width, int top, int x, int y, uint color)
    {
        if (x < 0 || x >= width)
            return;
        BinaryPrimitives.WriteUInt32LittleEndian(band[((((top - 1 - y) * width) + x) * 4)..], color);
    }

    private struct RleCursor
    {
        public int Pos;
        public int X;
        public int Y;
    }
}

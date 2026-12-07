using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Bmp;

// The channel rules: a channel narrower than 8 bits widens by bit replication and a wider one keeps its top 8 bits,
// 32-bit BI_RGB ignores the fourth byte, alpha counts for BI_ALPHABITFIELDS and for BI_BITFIELDS with an alpha mask in
// a 56, 108 or 124-byte header, an index past the palette is opaque black, and a pixel no run-length command paints is
// transparent.
/// <summary>The BMP codec: identifies and decodes BMP images as straight <see cref="PixelFormat.Bgra8"/>.</summary>
public sealed class BmpCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public BmpCodec() { }

    internal const int BandRows = 256;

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

        if (bmp.Encoding != BmpEncoding.Uncompressed)
        {
            sink.Begin(header);
            DecodeWarning? damage = BmpRle.Decode(source, in bmp, sink, cancellationToken);
            return damage is null ? Describe(bmp) : Describe(bmp) with { Warnings = [damage] };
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
                CodecCheckpoints.Check(CodecCheckpoints.BmpBand, bandY, ct);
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
}

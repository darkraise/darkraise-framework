using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Bmp;

// The channel rules: a channel narrower than 8 bits widens by bit replication and a wider one keeps its top 8 bits,
// 32-bit BI_RGB ignores the fourth byte, alpha counts for BI_ALPHABITFIELDS and for BI_BITFIELDS with an alpha mask in
// a 56, 108 or 124-byte header, an index past the palette is opaque black, and a pixel no run-length command paints is
// transparent. A file that ends inside its pixel data keeps the pixels it holds whole; every later pixel is zero and
// one warning names where the data stops.
/// <summary>The BMP codec: identifies and decodes BMP images as straight <see cref="PixelFormat.Bgra8"/>.</summary>
public sealed class BmpCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public BmpCodec() { }

    internal const int BandRows = 256;
    internal const string TruncatedCode = "bmp.truncated";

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
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile;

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
        BmpHeader bmp = ReadHeader(source, limits);
        return Describe(bmp, ReadProfile(source, bmp, limits), Truncation(bmp, source.Length));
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
        byte[]? profile = ReadProfile(source, bmp, request.Limits);
        var header = new ImageHeader(
            new SizeI(bmp.Width, bmp.Height),
            PixelFormat.Bgra8,
            1,
            profile,
            new RectI(0, 0, bmp.Width, bmp.Height)
        );

        sink.Begin(header);
        if (bmp.Encoding != BmpEncoding.Uncompressed)
            return Describe(bmp, profile, BmpRle.Decode(source, in bmp, sink, cancellationToken));

        DecodeRows(source, bmp, (int)Stride(bmp), sink, cancellationToken);
        return Describe(bmp, profile, Truncation(bmp, source.Length));
    }

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("The BMP codec does not encode.");

    private static ImageInfo Describe(BmpHeader bmp, byte[]? profile, DecodeWarning? damage) =>
        new()
        {
            FormatId = Info.Id,
            Width = bmp.Width,
            Height = bmp.Height,
            PixelFormat = PixelFormat.Bgra8,
            BitsPerSample = StoredBitDepth(bmp),
            FrameCount = 1,
            IccProfile = profile,
            Warnings = damage is null ? [] : [damage],
        };

    private static long Stride(BmpHeader bmp) => (((long)bmp.Width * bmp.BitCount) + 31) / 32 * 4;

    // The warning of an uncompressed file that ends inside its pixel data, which the header and the file's length
    // decide; the last stored row needs no padding. Compared by division: under lifted limits the stride times the
    // height passes 63 bits.
    private static DecodeWarning? Truncation(BmpHeader bmp, long sourceLength)
    {
        if (bmp.Encoding != BmpEncoding.Uncompressed)
            return null;
        long lastRow = (((long)bmp.Width * bmp.BitCount) + 7) / 8;
        long available = sourceLength - bmp.PixelOffset;
        return available >= lastRow && (available - lastRow) / Stride(bmp) >= bmp.Height - 1
            ? null
            : new DecodeWarning(TruncatedCode, $"the file ends inside the pixel data at byte {sourceLength}");
    }

    // The header reader keeps only a profile whose bytes are all inside the file, so the limit is the one check
    // left before the read.
    private static byte[]? ReadProfile(IByteSource source, BmpHeader bmp, DecodeLimits limits)
    {
        if (bmp.ProfileLength == 0)
            return null;
        if (bmp.ProfileLength > Math.Min(limits.MaxMetadataBytes, Array.MaxLength))
            throw new ImageLimitExceededException(
                $"The BMP colour profile is {bmp.ProfileLength} bytes; the metadata limit is {limits.MaxMetadataBytes} bytes."
            );
        var profile = new byte[bmp.ProfileLength];
        if (source.ReadAt(bmp.ProfileOffset, profile) < profile.Length)
            throw new MalformedFileException("The source ended before the length it reports.");
        return profile;
    }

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
    // A row the file does not hold whole keeps the pixels whose bytes are all there.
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
                int length = (int)Math.Clamp(source.Length - offset, 0, (long)rows * stride);
                if (length > 0 && source.ReadAt(offset, input.AsSpan(0, length)) < length)
                    throw new MalformedFileException("The source ended before the length it reports.");
                for (int r = 0; r < rows; r++)
                {
                    int y = bandY + r;
                    int sourceRow = (bmp.TopDown ? y : height - 1 - y) - firstSourceRow;
                    int held = (int)Math.Clamp(length - ((long)sourceRow * stride), 0, stride);
                    var row = input.AsSpan(sourceRow * stride, held);
                    var pixels = band.AsSpan(r * outStride, outStride);
                    int whole = (int)Math.Min(width, (long)held * 8 / bmp.BitCount);
                    if (whole == width)
                    {
                        BmpRows.DecodeRow(row, pixels, in bmp);
                        continue;
                    }
                    // Zeros are written: the pooled buffer holds whatever its last user left.
                    pixels.Clear();
                    if (whole > 0)
                    {
                        BmpHeader part = bmp with { Width = whole };
                        BmpRows.DecodeRow(row, pixels, in part);
                    }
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

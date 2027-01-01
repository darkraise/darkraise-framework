using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Pnm;

// The sample rules: a sample v of maxval m is delivered as (v x full + m / 2) / m in integer arithmetic, full being
// 255 for a maxval up to 255 and 65,535 above it; a bitmap's 1 is black, the sample 0; a two-byte sample stores its
// most significant byte first; a PFM's floats are delivered as stored, in host byte order. A file that ends inside
// its raster keeps the pixels it holds whole, in stored order; every later sample is zero and one warning names
// where the data stops. A plain token that is no number reads as 0 and a sample above the maxval as the maxval,
// with one warning for the first of them.
/// <summary>
/// The PNM codec: identifies, decodes and encodes the Netpbm formats PBM, PGM and PPM in their plain and raw forms
/// (<c>P1</c> to <c>P6</c>), PAM (<c>P7</c>) and PFM (<c>PF</c> and <c>Pf</c>). An image is delivered as the file
/// stores it: <see cref="PixelFormat.Gray8"/> for a bitmap, gray, gray with alpha, RGB or RGBA at 8 bits for a maxval
/// up to 255 and at 16 bits above it, and 32-bit float gray or RGB for a PFM, the top row first.
/// </summary>
/// <remarks>
/// Samples are scaled to the full range of their 8 or 16-bit type. A PAM's depth alone gives its format, whatever its
/// tuple type says: 1 is gray, 2 gray with alpha, 3 RGB and 4 RGB with alpha. A PFM's samples are delivered as
/// stored, not multiplied by its scale. Only the first image of a file is read, and comments are skipped.
/// </remarks>
public sealed class PnmCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public PnmCodec() { }

    internal const int BandRows = 256;

    // A header of a few bytes may declare the longest rows the limits allow, and 256 of those are tens of megabytes,
    // so a band is held to this size as well.
    private const int BandBytes = 1 << 20;

    internal const string TruncatedCode = "pnm.truncated";
    internal const string CorruptSampleCode = "pnm.corrupt-sample";

    private const int InputBytes = 1 << 16;

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array the encoder checks.
    private static readonly IReadOnlyList<PixelFormat> Encoded = Array.AsReadOnly(PnmEncoder.Formats);

    private static readonly ImageFormatInfo Info = new(
        "pnm",
        "PNM",
        [
            "image/x-portable-anymap",
            "image/x-portable-bitmap",
            "image/x-portable-graymap",
            "image/x-portable-pixmap",
            "image/x-portable-arbitrarymap",
            "image/x-portable-floatmap",
        ],
        [".pnm", ".pbm", ".pgm", ".ppm", ".pam", ".pfm"]
    );

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => Encoded;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 3;

    /// <summary>
    /// Tells whether <paramref name="header"/> opens with a Netpbm magic number: <c>P1</c> to <c>P7</c>, <c>PF</c>
    /// or <c>Pf</c>, followed by a whitespace byte.
    /// </summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True when the bytes are a magic number and whitespace.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) =>
        header.Length >= 3 && header[0] == 'P' && PnmHeader.IsMagic(header[1]) && PnmHeader.IsSpace(header[2]);

    /// <summary>
    /// Describes the image from its header, which lies in the file's first 65,536 bytes. A raw PNM, a PAM or a PFM
    /// that ends inside its raster is reported with a <c>pnm.truncated</c> warning.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="limits">The limits the declared size is held to.</param>
    /// <param name="cancellationToken">Checked once.</param>
    /// <returns>The size, the pixel format <see cref="Decode"/> delivers, and the warning of a file cut short.</returns>
    /// <exception cref="MalformedFileException">The header is cut, longer than 65,536 bytes or no PNM header, a size is zero, or the maxval or a PFM's scale is outside its values.</exception>
    /// <exception cref="UnsupportedFormatException">The file is a PAM of a depth above 4.</exception>
    /// <exception cref="ImageLimitExceededException">The declared size passes <paramref name="limits"/>.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        PnmHeader pnm = PnmHeader.Read(source, limits, cancellationToken);
        return Describe(in pnm, Truncation(in pnm, source.Length) is { } cut ? [cut] : []);
    }

    /// <summary>
    /// Decodes the image into <paramref name="sink"/> in bands of at most 256 rows and 1 MiB, or of one row where a
    /// row is longer. A raster that ends early keeps the pixels the file holds whole, zeroes the rest and adds a
    /// <c>pnm.truncated</c> warning; a plain token that is no number reads as 0 and a sample above the maxval as the
    /// maxval, and the first of them adds
    /// <c>pnm.corrupt-sample</c>.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The limits; the frame must be 0, and the region and the target size are not used.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">Checked for each band, and for each mebibyte of a plain raster.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warnings only a decode finds.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0.</exception>
    /// <exception cref="MalformedFileException">The header is cut, longer than 65,536 bytes or no PNM header, a size is zero, or the maxval or a PFM's scale is outside its values.</exception>
    /// <exception cref="UnsupportedFormatException">The file is a PAM of a depth above 4.</exception>
    /// <exception cref="ImageLimitExceededException">The declared size, or the bytes delivered, pass the request's limits.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        PnmHeader pnm = PnmHeader.Read(source, request.Limits, cancellationToken);
        long limit = request.Limits.MaxDecompressedBytes;
        if ((long)pnm.Width * pnm.Height > limit / pnm.PixelBytes)
            throw new ImageLimitExceededException(
                $"The PNM decodes to {pnm.PixelBytes} bytes for each of its {pnm.Width}x{pnm.Height} pixels; the limit is {limit} bytes."
            );

        sink.Begin(
            new ImageHeader(new SizeI(pnm.Width, pnm.Height), pnm.Format, 1, null, new RectI(0, 0, pnm.Width, pnm.Height))
        );
        long corruptAt;
        DecodeWarning? cut;
        if (pnm.IsPlain)
        {
            (bool whole, corruptAt) = DecodePlain(source, in pnm, sink, cancellationToken);
            cut = whole ? null : Truncated(source.Length);
        }
        else
        {
            corruptAt = DecodeRaw(source, in pnm, sink, cancellationToken);
            cut = Truncation(in pnm, source.Length);
        }

        var warnings = new List<DecodeWarning>(2);
        if (corruptAt >= 0)
            warnings.Add(
                new DecodeWarning(CorruptSampleCode, $"the sample at byte {corruptAt} is not a number from 0 to {pnm.MaxValue}")
            );
        if (cut is not null)
            warnings.Add(cut);
        return Describe(in pnm, warnings);
    }

    /// <summary>
    /// Writes one frame as the format <see cref="PnmEncoderOptions.Format"/> names, in its raw form unless
    /// <see cref="PnmEncoderOptions.Plain"/> is set. The samples are stored as the frame holds them, at a maxval of 255
    /// for 8-bit samples and 65,535 for 16-bit ones, so the file decodes back to the frame; a
    /// <see cref="PixelFormat.Bgra8"/> frame is stored red first and decodes as <see cref="PixelFormat.Rgba8"/>.
    /// Metadata and <see cref="PixelBuffer.Orientation"/> are not written: the pixels are stored as they are held.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="PnmEncoderOptions"/> encode with its defaults. No format converts the frame:
    /// each takes the frames <see cref="PnmFormat"/> names for it. The frame is read before a second one is asked
    /// for, and nothing is written when the encode is refused or cancelled.
    /// </remarks>
    /// <param name="frames">The one image, in a format of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">A <see cref="PnmEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Checked for each band of at most 256 rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, the frame is outside <see cref="EncodeFormats"/> or is not one the format
    /// takes, a <see cref="PnmFormat.Pbm"/> is given a sample other than 0 or 255, the plain form is asked of a
    /// <see cref="PnmFormat.Pam"/> or a <see cref="PnmFormat.Pfm"/>, or the file would pass 2 GiB.
    /// </exception>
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
        PnmEncoder.Encode(
            frames,
            output,
            options as PnmEncoderOptions ?? new PnmEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }

    private static ImageInfo Describe(in PnmHeader pnm, IReadOnlyList<DecodeWarning> warnings) =>
        new()
        {
            FormatId = Info.Id,
            Width = pnm.Width,
            Height = pnm.Height,
            PixelFormat = pnm.Format,
            BitsPerSample = pnm.BitsPerSample,
            FrameCount = 1,
            Warnings = warnings,
        };

    private static DecodeWarning Truncated(long sourceLength) =>
        new(TruncatedCode, $"the file ends inside the pixel data at byte {sourceLength}");

    // The warning of a raster of bits, bytes or floats that the file does not hold whole, which the header and the
    // file's length decide.
    private static DecodeWarning? Truncation(in PnmHeader pnm, long sourceLength)
    {
        if (pnm.IsPlain)
            return null;
        long needed = (long)pnm.StoredRowBytes * pnm.Height;
        return sourceLength - pnm.RasterOffset >= needed ? null : Truncated(sourceLength);
    }

    private static int Scale(int sample, int maxValue, int full) => (int)((((long)sample * full) + (maxValue / 2)) / maxValue);

    private static int RowsPerBand(int height, int outStride) => Math.Clamp(BandBytes / outStride, 1, Math.Min(BandRows, height));

    // Rows are stored without padding. A PFM stores the image's last row first, so each band's rows are one
    // contiguous block read backwards. Returns the offset of the first sample above the maxval, or -1.
    private static long DecodeRaw(IByteSource source, in PnmHeader pnm, IPixelSink sink, CancellationToken ct)
    {
        int height = pnm.Height;
        int stride = pnm.StoredRowBytes;
        int outStride = pnm.Width * pnm.PixelBytes;
        int bandRows = RowsPerBand(height, outStride);
        bool bottomUp = pnm.IsFloat;
        long corruptAt = -1;
        byte[] input = CodecBuffers.Rent(stride * bandRows);
        byte[] band = CodecBuffers.Rent(outStride * bandRows);
        try
        {
            // Stepped by the band's own rows: a fixed step would pass int.MaxValue under lifted limits.
            for (int bandY = 0, rows; bandY < height; bandY += rows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.PnmBand, bandY, ct);
                rows = Math.Min(bandRows, height - bandY);
                int firstStoredRow = bottomUp ? height - bandY - rows : bandY;
                long offset = pnm.RasterOffset + ((long)firstStoredRow * stride);
                int length = (int)Math.Clamp(source.Length - offset, 0, (long)rows * stride);
                if (length > 0 && source.ReadAt(offset, input.AsSpan(0, length)) < length)
                    throw new MalformedFileException("The source ended before the length it reports.");
                for (int r = 0; r < rows; r++)
                {
                    int storedRow = bottomUp ? rows - 1 - r : r;
                    int held = (int)Math.Clamp(length - ((long)storedRow * stride), 0, stride);
                    int corrupt = ConvertRow(
                        in pnm,
                        input.AsSpan(storedRow * stride, held),
                        band.AsSpan(r * outStride, outStride)
                    );
                    if (corrupt >= 0 && corruptAt < 0)
                        corruptAt = offset + ((long)storedRow * stride) + corrupt;
                }
                sink.WriteRows(0, bandY, rows, band.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            CodecBuffers.Return(input);
            CodecBuffers.Return(band);
        }
        return corruptAt;
    }

    // Converts the bytes the file holds of one row; a pixel it does not hold whole is zero, and so is every pixel
    // after it. Returns the index in stored of the first sample above the maxval, or -1.
    private static int ConvertRow(in PnmHeader pnm, ReadOnlySpan<byte> stored, Span<byte> pixels)
    {
        int corrupt = -1;
        int held;
        if (pnm.Raster == PnmRaster.Bits)
        {
            held = (int)Math.Min(pnm.Width, (long)stored.Length * 8);
            for (int x = 0; x < held; x++)
                pixels[x] = (stored[x >> 3] & (0x80 >> (x & 7))) != 0 ? (byte)0 : (byte)255;
        }
        else
        {
            int maxValue = pnm.MaxValue;
            held = stored.Length / pnm.PixelBytes * pnm.PixelBytes;
            stored = stored[..held];
            if (pnm.IsFloat)
            {
                if (pnm.BigEndian == BitConverter.IsLittleEndian)
                    BinaryPrimitives.ReverseEndianness(
                        MemoryMarshal.Cast<byte, uint>(stored),
                        MemoryMarshal.Cast<byte, uint>(pixels[..held])
                    );
                else
                    stored.CopyTo(pixels);
            }
            else if (!pnm.Wide)
            {
                if (maxValue == 255)
                {
                    stored.CopyTo(pixels);
                }
                else
                {
                    for (int k = 0; k < held; k++)
                    {
                        int sample = stored[k];
                        if (sample > maxValue)
                        {
                            if (corrupt < 0)
                                corrupt = k;
                            sample = maxValue;
                        }
                        pixels[k] = (byte)Scale(sample, maxValue, 255);
                    }
                }
            }
            else
            {
                Span<ushort> wide = MemoryMarshal.Cast<byte, ushort>(pixels[..held]);
                for (int k = 0; k < wide.Length; k++)
                {
                    int sample = BinaryPrimitives.ReadUInt16BigEndian(stored[(k * 2)..]);
                    if (sample > maxValue)
                    {
                        if (corrupt < 0)
                            corrupt = k * 2;
                        sample = maxValue;
                    }
                    wide[k] = (ushort)Scale(sample, maxValue, 65_535);
                }
            }
        }
        // Zeros are written: the pooled buffer holds whatever its last user left.
        pixels[held..].Clear();
        return corrupt;
    }

    // A plain raster is one stream of tokens, read through a 64 KiB window that all the bands share. Not whole
    // when the file ends before the last sample: the pixel the end falls in and every pixel after it are zero.
    private static (bool Whole, long CorruptAt) DecodePlain(
        IByteSource source,
        in PnmHeader pnm,
        IPixelSink sink,
        CancellationToken ct
    )
    {
        int height = pnm.Height;
        int outStride = pnm.Width * pnm.PixelBytes;
        int bandRows = RowsPerBand(height, outStride);
        bool whole = true;
        long corruptAt;
        byte[] buffer = CodecBuffers.Rent(InputBytes);
        byte[] band = CodecBuffers.Rent(outStride * bandRows);
        try
        {
            var tokens = new Tokens(source, buffer, pnm.RasterOffset, ct);
            // Stepped by the band's own rows: a fixed step would pass int.MaxValue under lifted limits.
            for (int bandY = 0, rows; bandY < height; bandY += rows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.PnmBand, bandY, ct);
                rows = Math.Min(bandRows, height - bandY);
                Span<byte> pixels = band.AsSpan(0, rows * outStride);
                if (whole)
                    whole = Fill(ref tokens, in pnm, pixels);
                else
                    pixels.Clear();
                sink.WriteRows(0, bandY, rows, pixels, outStride);
            }
            corruptAt = tokens.CorruptAt;
        }
        finally
        {
            CodecBuffers.Return(buffer);
            CodecBuffers.Return(band);
        }
        return (whole, corruptAt);
    }

    private static bool Fill(ref Tokens tokens, in PnmHeader pnm, Span<byte> pixels)
    {
        int maxValue = pnm.MaxValue;
        bool bits = pnm.Raster == PnmRaster.PlainBits;
        Span<ushort> wide = pnm.Wide ? MemoryMarshal.Cast<byte, ushort>(pixels) : default;
        int samples = pixels.Length / pnm.SampleBytes;
        for (int k = 0; k < samples; k++)
        {
            int sample = bits ? tokens.Bit() : tokens.Number(maxValue);
            if (sample < 0)
            {
                pixels[(k / pnm.Channels * pnm.PixelBytes)..].Clear();
                return false;
            }
            if (bits)
                pixels[k] = sample == 0 ? (byte)255 : (byte)0;
            else if (pnm.Wide)
                wide[k] = (ushort)Scale(sample, maxValue, 65_535);
            else
                pixels[k] = (byte)Scale(sample, maxValue, 255);
        }
        return true;
    }

    // The bytes of a plain raster, one at a time, a comment read as the line end that closes it. The token is
    // checked each time the bytes consumed since the raster's start reach another mebibyte.
    private ref struct Tokens(IByteSource source, byte[] buffer, long start, CancellationToken ct)
    {
        private readonly IByteSource _source = source;
        private readonly byte[] _buffer = buffer;
        private readonly long _start = start;
        private readonly CancellationToken _ct = ct;

        // The window holds the bytes from _windowAt, counted from the raster's start; _checkAt is the index in it at
        // which the next check is due, which lies past the window until the check's mebibyte falls inside it.
        private long _windowAt;
        private int _filled;
        private int _index;
        private long _nextCheck = CodecCheckpoints.InputInterval;
        private int _checkAt = CodecCheckpoints.InputInterval;

        // The offset in the file of the first token that is no number or lies above the maxval, or -1.
        public long CorruptAt { get; private set; } = -1;

        // The next bit of a plain bitmap, or -1 at the end of the file. A digit above 1 reads as 1 and a byte that
        // is no digit as 0.
        public int Bit()
        {
            int next;
            do
            {
                next = Next();
            } while (PnmHeader.IsSpace(next));
            if (next is < 0 or '0' or '1')
                return next < 0 ? -1 : next - '0';
            Corrupt(Offset - 1);
            return PnmHeader.IsDigit(next) ? 1 : 0;
        }

        // The next token as a sample, or -1 at the end of the file. The end of the file ends a token as whitespace
        // does.
        public int Number(int maxValue)
        {
            int next;
            do
            {
                next = Next();
            } while (PnmHeader.IsSpace(next));
            if (next < 0)
                return -1;
            long at = Offset - 1;
            bool numeric = true;
            int value = 0;
            do
            {
                if (PnmHeader.IsDigit(next))
                    value = Math.Min((value * 10) + (next - '0'), maxValue + 1);
                else
                    numeric = false;
                next = Next();
            } while (next >= 0 && !PnmHeader.IsSpace(next));
            if (numeric && value <= maxValue)
                return value;
            Corrupt(at);
            return numeric ? maxValue : 0;
        }

        private readonly long Offset => _start + _windowAt + _index;

        private void Corrupt(long at)
        {
            if (CorruptAt < 0)
                CorruptAt = at;
        }

        private int Next()
        {
            int value = Byte();
            if (value != '#')
                return value;
            do
            {
                value = Byte();
            } while (value >= 0 && value != '\n' && value != '\r');
            return value;
        }

        private int Byte()
        {
            if (_index == _filled && !Refill())
                return -1;
            byte value = _buffer[_index++];
            if (_index == _checkAt)
            {
                CodecCheckpoints.Check(CodecCheckpoints.PnmToken, _windowAt + _index, _ct);
                _nextCheck += CodecCheckpoints.InputInterval;
                _checkAt = (int)(_nextCheck - _windowAt);
            }
            return value;
        }

        private bool Refill()
        {
            _windowAt += _index;
            _index = 0;
            long offset = _start + _windowAt;
            _filled = (int)Math.Clamp(_source.Length - offset, 0, InputBytes);
            if (_filled > 0 && _source.ReadAt(offset, _buffer.AsSpan(0, _filled)) < _filled)
                throw new MalformedFileException("The source ended before the length it reports.");
            _checkAt = (int)(_nextCheck - _windowAt);
            return _filled > 0;
        }
    }
}

// Origin: https://github.com/phoboslab/qoi/blob/ffb2d2cb74a1de60819b21b939f7209aa53e91c1/qoi.h
// Version: ffb2d2cb74a1de60819b21b939f7209aa53e91c1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Qoi;

// The decoder is qoi_decode, with these differences. The chunks are read through a 64 KiB window and the pixels are
// delivered in bands, so neither the file nor the image is held whole. The size is held to the request's limits, not
// to QOI_PIXELS_MAX. qoi_decode takes a file's last eight bytes for the end marker without reading them, and repeats
// the last pixel for every pixel the chunks before them do not give; here every byte after the header is chunk data
// until the last pixel is decoded, so a file may end with its last chunk. The data ends early where the file ends, or
// where its last eight bytes are the end marker and stand where a chunk is due with pixels still owed: a pixel whose
// chunk the data does not hold whole is zero, as is every pixel after it, with one warning that names where the data
// ends. What follows the last pixel is not read.
//
// The encoder is qoi_encode: the same chunks, chosen in the same order, so a frame's file is the one qoi.h writes for
// the same pixels and channel count. The frame is read row by row, without its row padding, and the size is held to
// one array of qoi_encode's worst case, not to QOI_PIXELS_MAX.
/// <summary>
/// The QOI codec: identifies, decodes and encodes Quite OK Image files. An image is delivered as the file stores it,
/// <see cref="PixelFormat.Rgb8"/> for a file of 3 channels and <see cref="PixelFormat.Rgba8"/> for one of 4, the top
/// row first.
/// </summary>
/// <remarks>
/// The header's colourspace byte is checked and not reported. The 8-byte end marker is not required: a file is whole
/// when its chunks give every pixel.
/// </remarks>
public sealed class QoiCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public QoiCodec() { }

    internal const int BandRows = 256;
    internal const string TruncatedCode = "qoi.truncated";

    private const int HeaderBytes = 14;
    private const int InputBytes = 1 << 16;

    // The longest chunk: QOI_OP_RGBA, its tag and four operands.
    private const int MaxChunkBytes = 5;

    private const int OpIndex = 0x00;
    private const int OpDiff = 0x40;
    private const int OpLuma = 0x80;
    private const int OpRgb = 0xFE;
    private const int OpRgba = 0xFF;
    private const int OpRun = 0xC0;
    private const int Mask2 = 0xC0;

    // The longest run one chunk holds: the tags of 63 and 64 copies are QOI_OP_RGB and QOI_OP_RGBA.
    private const int MaxRun = 62;

    // qoi_padding: seven zero bytes and a 1.
    private static ReadOnlySpan<byte> EndMarker => [0, 0, 0, 0, 0, 0, 0, 1];

    // The pixel before the first: (0, 0, 0, 255), red in the lowest byte.
    private const uint StartPixel = 0xFF00_0000;

    private static readonly ImageFormatInfo Info = new("qoi", "QOI", ["image/qoi"], [".qoi"]);

    private static readonly PixelFormat[] Encoded = [PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Bgra8];

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array Encode checks.
    private static readonly IReadOnlyList<PixelFormat> EncodedList = Array.AsReadOnly(Encoded);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodedList;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 4;

    /// <summary>Tells whether <paramref name="header"/> opens with the magic bytes <c>qoif</c>.</summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True when the bytes are the magic.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("qoif"u8);

    /// <summary>Describes the image from its 14-byte header; nothing after it is read.</summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="limits">The limits the declared size is held to.</param>
    /// <param name="cancellationToken">Checked once.</param>
    /// <returns>The size and the pixel format <see cref="Decode"/> delivers.</returns>
    /// <exception cref="MalformedFileException">The header is cut or no QOI header, a size is zero, or the channel count or the colourspace is outside its values.</exception>
    /// <exception cref="LimitExceededException">The declared size passes <paramref name="limits"/>.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        Header qoi = ReadHeader(source, limits);
        return Describe(in qoi, []);
    }

    /// <summary>
    /// Decodes the image into <paramref name="sink"/> in bands of at most 256 rows. A file whose chunks end before
    /// its last pixel, at the end of the file or at its end marker, keeps the pixels whose chunks it holds whole,
    /// zeroes the rest and adds a <c>qoi.truncated</c> warning.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="request">The limits; the frame must be 0, and the region and the target size are not used.</param>
    /// <param name="sink">Receives the header and the rows.</param>
    /// <param name="cancellationToken">Checked for each band, and for each mebibyte of chunks.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warning of a file cut short.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0.</exception>
    /// <exception cref="MalformedFileException">The header is cut or no QOI header, a size is zero, or the channel count or the colourspace is outside its values.</exception>
    /// <exception cref="LimitExceededException">The declared size, or the bytes delivered, pass the request's limits.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        Header qoi = ReadHeader(source, request.Limits);
        long limit = request.Limits.MaxDecompressedBytes;
        if ((long)qoi.Width * qoi.Height > limit / qoi.Channels)
            throw new LimitExceededException(
                $"The QOI decodes to {qoi.Channels} bytes for each of its {qoi.Width}x{qoi.Height} pixels; the limit is {limit} bytes."
            );

        sink.Begin(
            new ImageHeader(new SizeI(qoi.Width, qoi.Height), qoi.Format, 1, null, new RectI(0, 0, qoi.Width, qoi.Height))
        );
        long end = DecodeChunks(source, in qoi, sink, cancellationToken);
        return Describe(
            in qoi,
            end < 0 ? [] : [new DecodeWarning(TruncatedCode, $"the pixel data ends before the last pixel at byte {end}")]
        );
    }

    /// <summary>
    /// Writes one frame: the header, the chunks <c>qoi.h</c> chooses for the same pixels, and the end marker. An
    /// <see cref="PixelFormat.Rgb8"/> frame is written with 3 channels and an <see cref="PixelFormat.Rgba8"/> or
    /// <see cref="PixelFormat.Bgra8"/> frame with 4, red first, so the file decodes back to the frame's colours.
    /// Metadata and <see cref="PixelBuffer.Orientation"/> are not written: the pixels are stored as they are held.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="QoiEncoderOptions"/> encode with its defaults. The frame is read before a
    /// second one is asked for, and nothing is written when the encode is refused or cancelled.
    /// </remarks>
    /// <param name="frames">The one image, in a format of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">A <see cref="QoiEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Checked for each band of at most 256 rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, the frame is outside <see cref="EncodeFormats"/>, or the file could pass
    /// 2 GiB.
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
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        PixelFormat input = buffer.Format;
        if (Array.IndexOf(Encoded, input) < 0)
            throw new ArgumentException($"QOI encodes {string.Join(", ", Encoded)}, not {input}.", nameof(frames));
        int width = buffer.Width;
        int height = buffer.Height;
        int channels = input.ChannelCount;
        // qoi_encode's size: no pixel takes more than its channels and a tag.
        long most = HeaderBytes + ((long)width * height * (channels + 1)) + EndMarker.Length;
        if (most > Array.MaxLength)
            throw new ArgumentException($"An image of {width}x{height} pixels is too large for a QOI.", nameof(frames));

        // The file is built before the enumerator advances and written after it, so a refused or cancelled encode
        // writes nothing and the caller may reuse the frame's buffer as soon as a second frame is asked for.
        var file = new byte[most];
        "qoif"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), (uint)height);
        file[12] = (byte)channels;
        file[13] = options is QoiEncoderOptions { LinearColorspace: true } ? (byte)1 : (byte)0;
        int length = HeaderBytes + EncodeChunks(buffer, file.AsSpan(HeaderBytes), cancellationToken);
        EndMarker.CopyTo(file.AsSpan(length));
        length += EndMarker.Length;

        if (frame.MoveNext())
            throw new ArgumentException("QOI encodes a single frame.", nameof(frames));
        // An image of one band has one check; a token cancelled after it still stops the encode here.
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(file, 0, length);
    }

    private readonly record struct Header(int Width, int Height, int Channels)
    {
        public PixelFormat Format => Channels == 4 ? PixelFormat.Rgba8 : PixelFormat.Rgb8;
    }

    private static ImageInfo Describe(in Header qoi, IReadOnlyList<DecodeWarning> warnings) =>
        new()
        {
            FormatId = Info.Id,
            Width = qoi.Width,
            Height = qoi.Height,
            PixelFormat = qoi.Format,
            BitsPerSample = 8,
            FrameCount = 1,
            Warnings = warnings,
        };

    // The magic, the size as two big-endian 32-bit numbers, the channel count and the colourspace. qoi_decode
    // refuses the same values; a size past the limits is a limit refusal here.
    private static Header ReadHeader(IByteSource source, DecodeLimits limits)
    {
        if (source.Length < HeaderBytes)
            throw new MalformedFileException("The file ends inside its QOI header.");
        Span<byte> head = stackalloc byte[HeaderBytes];
        if (source.ReadAt(0, head) < HeaderBytes)
            throw new MalformedFileException("The source ended before the length it reports.");
        if (!head.StartsWith("qoif"u8))
            throw new MalformedFileException("The file does not open with the QOI magic.");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(head[8..]);
        int channels = head[12];
        int colourspace = head[13];
        if (width == 0 || height == 0)
            throw new MalformedFileException($"The QOI declares an invalid size {width}x{height}.");
        if (channels is not (3 or 4))
            throw new MalformedFileException($"The QOI declares {channels} channels, not 3 or 4.");
        if (colourspace > 1)
            throw new MalformedFileException($"The QOI declares the colourspace {colourspace}, not 0 or 1.");
        if (width > int.MaxValue)
            throw new LimitExceededException($"The image is {width} pixels wide; the limit is {limits.MaxWidth}.");
        if (height > int.MaxValue)
            throw new LimitExceededException($"The image is {height} pixels tall; the limit is {limits.MaxHeight}.");
        limits.CheckImage((int)width, (int)height);
        // A band is one buffer. Only limits raised far above their defaults let a width through that fails this.
        if ((long)width * channels * Math.Min(height, BandRows) > Array.MaxLength)
            throw new LimitExceededException($"A QOI {width} pixels wide is too wide to decode in bands.");
        return new Header((int)width, (int)height, channels);
    }

    // The chunks are one stream that all the bands share. Returns -1, or the offset in the file at which the chunks
    // end before the last pixel: the band the end falls in is zero from that pixel on, and every later band is zero.
    private static long DecodeChunks(IByteSource source, in Header qoi, IPixelSink sink, CancellationToken ct)
    {
        int height = qoi.Height;
        int stride = qoi.Width * qoi.Channels;
        bool whole = true;
        long end;
        // A colour is read as four bytes, one more than the last chunk may have.
        byte[] buffer = CodecBuffers.Rent(InputBytes + MaxChunkBytes);
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, height));
        try
        {
            Span<uint> index = stackalloc uint[64];
            index.Clear();
            var chunks = new Chunks(source, buffer, index, ct);
            for (int y = 0; y < height; y += BandRows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.QoiBand, y, ct);
                int rows = Math.Min(BandRows, height - y);
                Span<byte> pixels = band.AsSpan(0, rows * stride);
                if (whole)
                    whole = chunks.Fill(pixels, qoi.Channels);
                else
                    pixels.Clear();
                sink.WriteRows(0, y, rows, pixels, stride);
            }
            end = whole ? -1 : chunks.End;
        }
        finally
        {
            CodecBuffers.Return(buffer);
            CodecBuffers.Return(band);
        }
        return end;
    }

    // QOI_COLOR_HASH, where a pixel lies in the index: red by 3, green by 5, blue by 7 and alpha by 11, two products at a
    // time, whose sums meet from bit 16 on.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Slot(uint pixel) =>
        (int)((((pixel & 0x00FF_00FF) * 0x0003_0007) + (((pixel >> 8) & 0x00FF_00FF) * 0x0005_000B)) >> 16) & 63;

    // qoi_encode's loop. Returns the count of chunk bytes written. A run is written when it reaches 62 pixels, when
    // another pixel follows it and after the last pixel; of the other chunks the first that holds the pixel is taken:
    // the index entry, the difference from the pixel before, the green difference, the colour, the colour with alpha.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int EncodeChunks(PixelBuffer buffer, Span<byte> chunks, CancellationToken ct)
    {
        int channels = buffer.Format.ChannelCount;
        int rowBytes = buffer.Width * channels;
        bool blueFirst = buffer.Format == PixelFormat.Bgra8;
        Span<uint> index = stackalloc uint[64];
        index.Clear();
        uint previous = StartPixel;
        int run = 0;
        int at = 0;
        for (int y = 0; y < buffer.Height; y++)
        {
            if (y % BandRows == 0)
                CodecCheckpoints.Check(CodecCheckpoints.QoiEncodeBand, y, ct);
            ReadOnlySpan<byte> row = buffer.GetRow(0, y)[..rowBytes];
            for (int x = 0; x < row.Length; x += channels)
            {
                // Red in the lowest byte and alpha in the highest, as the decoder holds a pixel.
                uint pixel =
                    channels == 4
                        ? BinaryPrimitives.ReadUInt32LittleEndian(row[x..])
                        : 0xFF00_0000 | row[x] | ((uint)row[x + 1] << 8) | ((uint)row[x + 2] << 16);
                if (blueFirst)
                    pixel = (pixel & 0xFF00_FF00) | ((pixel & 0xFF) << 16) | ((pixel >> 16) & 0xFF);

                if (pixel == previous)
                {
                    if (++run == MaxRun)
                    {
                        chunks[at++] = OpRun | (MaxRun - 1);
                        run = 0;
                    }
                    continue;
                }

                if (run > 0)
                {
                    chunks[at++] = (byte)(OpRun | (run - 1));
                    run = 0;
                }

                int slot = Slot(pixel);
                if (index[slot] == pixel)
                {
                    chunks[at++] = (byte)(OpIndex | slot);
                }
                else if (pixel >> 24 != previous >> 24)
                {
                    index[slot] = pixel;
                    chunks[at] = OpRgba;
                    BinaryPrimitives.WriteUInt32LittleEndian(chunks[(at + 1)..], pixel);
                    at += 5;
                }
                else
                {
                    index[slot] = pixel;
                    // Differences wrap around at 8 bits, as qoi_encode's signed chars do.
                    int red = (sbyte)((byte)pixel - (byte)previous);
                    int green = (sbyte)((byte)(pixel >> 8) - (byte)(previous >> 8));
                    int blue = (sbyte)((byte)(pixel >> 16) - (byte)(previous >> 16));
                    int redToGreen = (sbyte)(red - green);
                    int blueToGreen = (sbyte)(blue - green);
                    if (red is > -3 and < 2 && green is > -3 and < 2 && blue is > -3 and < 2)
                    {
                        chunks[at++] = (byte)(OpDiff | ((red + 2) << 4) | ((green + 2) << 2) | (blue + 2));
                    }
                    else if (redToGreen is > -9 and < 8 && green is > -33 and < 32 && blueToGreen is > -9 and < 8)
                    {
                        chunks[at++] = (byte)(OpLuma | (green + 32));
                        chunks[at++] = (byte)(((redToGreen + 8) << 4) | (blueToGreen + 8));
                    }
                    else
                    {
                        chunks[at] = OpRgb;
                        chunks[at + 1] = (byte)pixel;
                        chunks[at + 2] = (byte)(pixel >> 8);
                        chunks[at + 3] = (byte)(pixel >> 16);
                        at += 4;
                    }
                }

                previous = pixel;
            }
        }

        if (run > 0)
            chunks[at++] = (byte)(OpRun | (run - 1));
        return at;
    }

    // The state of qoi_decode's loop between two bands: the running pixel (red in the lowest byte, alpha in the
    // highest), the index of the pixels seen, the copies a run still owes, and the window the chunks are read through.
    // The token is checked at the first chunk end a mebibyte or more of chunks past the last such check.
    private ref struct Chunks(IByteSource source, byte[] buffer, Span<uint> index, CancellationToken ct)
    {
        private readonly IByteSource _source = source;
        private readonly byte[] _buffer = buffer;
        private readonly Span<uint> _index = index;
        private readonly CancellationToken _ct = ct;
        private readonly long _length = source.Length;

        // The window holds _held bytes from _windowAt on, counted from the first chunk; _at is the next byte in it,
        // and _checkAt the index in it at or past which the next check is due.
        private long _windowAt;
        private int _held;
        private int _at;
        private long _nextCheck = CodecCheckpoints.InputInterval;
        private int _checkAt = CodecCheckpoints.InputInterval;
        private uint _pixel = StartPixel;
        private int _run;

        // The offset in the file at which the chunks ended, once Fill has returned false.
        public long End { get; private set; }

        // Decodes the next pixels.Length / channels pixels. False when the chunks end first: the pixel whose chunk
        // they do not hold whole and every pixel after it are zero.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public bool Fill(Span<byte> pixels, int channels)
        {
            ref byte window = ref MemoryMarshal.GetArrayDataReference(_buffer);
            ref uint index = ref MemoryMarshal.GetReference(_index);
            uint pixel = _pixel;
            int run = _run;
            int at = _at;
            for (int done = 0; done < pixels.Length; done += channels)
            {
                if (run > 0)
                {
                    run--;
                }
                else
                {
                    // A chunk with more than the end marker's bytes behind it in the window needs none of these checks.
                    if (_held - at <= EndMarker.Length && !Available(ref at))
                    {
                        // Zeros are written: the pooled buffer holds whatever its last user left.
                        pixels[done..].Clear();
                        return false;
                    }

                    uint first = Unsafe.Add(ref window, at);
                    if (first < OpDiff)
                    {
                        pixel = Unsafe.Add(ref index, first);
                        at++;
                    }
                    else if (first < OpLuma)
                    {
                        pixel = Add(
                            pixel,
                            ((int)(first >> 4) & 0x03) - 2,
                            ((int)(first >> 2) & 0x03) - 2,
                            ((int)first & 0x03) - 2
                        );
                        at++;
                    }
                    else if (first < OpRun)
                    {
                        int second = Unsafe.Add(ref window, at + 1);
                        int green = (int)(first & 0x3F) - 32;
                        pixel = Add(pixel, green - 8 + (second >> 4), green, green - 8 + (second & 0x0F));
                        at += 2;
                    }
                    else if (first < OpRgb)
                    {
                        run = (int)first & 0x3F;
                        at++;
                    }
                    else
                    {
                        uint colour = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref window, at + 1));
                        if (!BitConverter.IsLittleEndian)
                            colour = BinaryPrimitives.ReverseEndianness(colour);
                        pixel = first == OpRgba ? colour : (pixel & 0xFF00_0000) | (colour & 0x00FF_FFFF);
                        at += (int)first - OpRgb + 4;
                    }

                    Unsafe.Add(ref index, Slot(pixel)) = pixel;
                    if (at >= _checkAt)
                    {
                        _at = at;
                        Check();
                    }
                }

                if (channels == 4)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(pixels[done..], pixel);
                }
                else
                {
                    Span<byte> to = pixels.Slice(done, 3);
                    to[0] = (byte)pixel;
                    to[1] = (byte)(pixel >> 8);
                    to[2] = (byte)(pixel >> 16);
                }
            }

            _at = at;
            _pixel = pixel;
            _run = run;
            return true;
        }

        // Whether the window holds the next chunk whole, after it has moved on when it had to.
        private bool Available(ref int at)
        {
            _at = at;
            int available = _held - at;
            // Eight bytes, not a chunk's five: the end marker is told from eight index chunks only with all
            // of it in the window.
            if (available < EndMarker.Length && HeaderBytes + _windowAt + _held < _length)
                available = Refill();
            at = _at;
            int first = available > 0 ? _buffer[at] : 0;
            int length =
                first >= OpRgb ? first - OpRgb + 4
                : (first & Mask2) == OpLuma ? 2
                : 1;
            bool marker = first == OpIndex && available == EndMarker.Length && AtEndMarker(at);
            if (available >= length && !marker)
                return true;
            End = marker ? _length - EndMarker.Length : _length;
            return false;
        }

        // The pixel with a difference added to each colour, each wrapping around at 8 bits; alpha stays.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Add(uint pixel, int red, int green, int blue) =>
            (pixel & 0xFF00_0000)
            | (byte)(pixel + red)
            | ((uint)(byte)((pixel >> 8) + green) << 8)
            | ((uint)(byte)((pixel >> 16) + blue) << 16);

        // Whether the eight bytes left in the window are the file's last and hold the end marker. A chunk is due
        // here, so a file that ends with chunks of this shape is read as one that ends with its marker; qoi_decode
        // reads no file's last eight bytes.
        private readonly bool AtEndMarker(int at) =>
            HeaderBytes + _windowAt + _held == _length && _buffer.AsSpan(at, EndMarker.Length).SequenceEqual(EndMarker);

        // Moves the window to the next chunk. The bytes it then holds, which are fewer than the longest chunk only
        // where the file ends.
        private int Refill()
        {
            _windowAt += _at;
            _at = 0;
            long offset = HeaderBytes + _windowAt;
            _held = (int)Math.Clamp(_length - offset, 0, InputBytes);
            if (_held > 0 && _source.ReadAt(offset, _buffer.AsSpan(0, _held)) < _held)
                throw new MalformedFileException("The source ended before the length it reports.");
            _checkAt = (int)Math.Min(_nextCheck - _windowAt, int.MaxValue);
            return _held;
        }

        private void Check()
        {
            long consumed = _windowAt + _at;
            CodecCheckpoints.Check(CodecCheckpoints.QoiRun, consumed, _ct);
            _nextCheck = consumed + CodecCheckpoints.InputInterval;
            _checkAt = (int)Math.Min(_nextCheck - _windowAt, int.MaxValue);
        }
    }
}

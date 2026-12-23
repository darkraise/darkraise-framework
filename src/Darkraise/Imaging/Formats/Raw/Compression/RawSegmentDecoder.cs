using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>
/// Decodes the segments of one picture, one at a time, with buffers that it rents once. Each worker has its own.
/// </summary>
internal sealed class RawSegmentDecoder : IDisposable
{
    // Rows are read together up to this many bytes, which are also enough for the samples a codec's rows are converted in.
    private const int ReadBytes = 64 * 1024;

    private const int PresetDictionaryFlag = 0x20;

    private readonly IByteSource _source;
    private readonly RawSegmentLayout _layout;
    private readonly RawDecodeContext _context;
    private readonly DecodeLimits _codecLimits;
    private readonly RawSegmentPlacer _placer;
    private readonly bool _isFloat;
    private readonly int _channels;
    private readonly long _mostSamples;
    private readonly byte[] _input;
    private readonly byte[] _samples;
    private readonly byte[] _scratch;
    private readonly byte[]? _jpegStart;

    /// <param name="source">The file.</param>
    /// <param name="layout">How the segments are stored.</param>
    /// <param name="frame">Gets the samples.</param>
    /// <param name="context">The decode.</param>
    /// <param name="jpegStart">
    /// What <see cref="SharedTablesSource.Start"/> made of the layout's JPEG tables, one for all decoders; null when there are
    /// none, or damaged ones.
    /// </param>
    public RawSegmentDecoder(
        IByteSource source,
        RawSegmentLayout layout,
        RawFrame frame,
        RawDecodeContext context,
        byte[]? jpegStart
    )
    {
        _jpegStart = jpegStart;
        _source = new CancellableSource(source, context.CancellationToken);
        _layout = layout;
        _context = context;
        _isFloat = frame.IsFloat;
        _channels = frame.Channels;
        _placer = new RawSegmentPlacer(layout, frame);

        // A frame may hold a little more than its segment, whose last strip is short; not many times more.
        _mostSamples = 2L * layout.SegmentWidth * layout.SegmentHeight * frame.Channels;
        // The caller's limits are the picture's, past which a tile may reach, and a frame need not have its segment's shape.
        int side = (int)Math.Min(_mostSamples, int.MaxValue);
        _codecLimits = context.Limits with { MaxWidth = side, MaxHeight = side, MaxPixels = _mostSamples };
        (int input, int samples, int scratch) = BufferBytes(layout, frame);
        _input = CodecBuffers.Rent(input);
        _samples = CodecBuffers.Rent(samples);
        _scratch = CodecBuffers.Rent(scratch);
    }

    /// <summary>The bytes one decoder rents.</summary>
    public static long HeldBytes(RawSegmentLayout layout, RawFrame frame)
    {
        (int input, int samples, int scratch) = BufferBytes(layout, frame);
        return (long)input + samples + scratch;
    }

    /// <param name="segment">Which one.</param>
    /// <param name="codecBytes">What a codec may hold beside the decoder's own buffers.</param>
    /// <exception cref="ImageLimitExceededException">The segment is too large, or its codec needs more memory.</exception>
    public void Decode(int segment, long codecBytes)
    {
        _context.CancellationToken.ThrowIfCancellationRequested();
        _placer.Start(segment);
        long offset = _layout.Offsets[segment];
        long length = _layout.ByteCounts[segment];
        switch (_layout.Compression)
        {
            case 1:
                DecodeRows(new TiffSegmentInput(_source, offset, length, false, $"Segment {segment}"), 1);
                break;
            case 7:
                DecodeJpeg(offset, length, codecBytes);
                break;
            case 8 or 32946:
                Inflate(segment, offset, length);
                break;
            case 34892:
                DecodeDctJpeg(offset, length, codecBytes);
                break;
            default:
                DecodeJpegXl(offset, length, codecBytes);
                break;
        }

        if (!_placer.IsFull)
            throw new MalformedFileException($"Segment {segment} holds {_placer.Wanted} samples fewer than its place takes.");
    }

    public void Dispose()
    {
        CodecBuffers.Return(_input);
        CodecBuffers.Return(_samples);
        CodecBuffers.Return(_scratch);
    }

    private static (int Input, int Samples, int Scratch) BufferBytes(RawSegmentLayout layout, RawFrame frame)
    {
        long row = (long)layout.SegmentWidth * frame.Channels;
        int sample = frame.IsFloat ? sizeof(float) : sizeof(ushort);
        long input;
        long samples;
        long scratch = 0;
        switch (layout.Compression)
        {
            case 1 or 8 or 32946:
                long stored = RowBytes(layout, frame.Channels);
                input = Math.Max(stored, ReadBytes) + RawSampleUnpacker.Slack;
                samples = row * sample;
                scratch = layout.Compression != 1 && layout.Predictor is 3 or 34894 or 34895 ? stored : 0;
                break;
            case 7:
                input = LosslessJpegReader.WindowBytes;
                samples = sample * Math.Min(row * layout.SegmentHeight, ushort.MaxValue * LosslessJpegReader.MaxComponents);
                scratch = samples;
                break;
            default:
                input = 0;
                samples = frame.IsFloat ? 0 : Math.Min(row, ReadBytes) * sample;
                break;
        }

        long largest = Math.Max(input, Math.Max(samples, scratch));
        return largest <= Array.MaxLength
            ? ((int)input, (int)samples, (int)scratch)
            : throw new ImageLimitExceededException($"A row of a raw picture's segment takes {largest} bytes.");
    }

    private static long RowBytes(RawSegmentLayout layout, int channels) =>
        RawSegments.Count((long)layout.SegmentWidth * channels * layout.BitsPerSample, 8);

    private void DecodeJpeg(long offset, long length, long codecBytes)
    {
        using LosslessJpegReader? reader = LosslessJpegReader.TryOpen(
            _source,
            offset,
            length,
            _mostSamples,
            _layout.Category16HasBits,
            _context,
            _input,
            _scratch
        );
        if (reader is null)
        {
            DecodeDctJpeg(offset, length, codecBytes);
            return;
        }

        if (reader.LumaSamples > 1)
            throw new UnsupportedFormatException("A lossless JPEG segment has subsampled components.");

        Span<ushort> row = MemoryMarshal.Cast<byte, ushort>(_samples.AsSpan())[..(reader.Width * reader.SamplesPerUnit)];
        for (int y = 0; y < reader.Height && !_placer.IsFull; y++)
        {
            reader.ReadRow(row);
            _placer.Write<ushort>(row);
        }
    }

    // The codec reads the whole stream into an array, which its own limit does not count.
    private void DecodeDctJpeg(long offset, long length, long codecBytes)
    {
        using var segment = new SliceSource(_source, offset, length);
        // Lossless segments leave the shared tables alone, whatever those hold, so only a DCT one finds them damaged.
        if (_jpegStart is null && _layout.JpegTables is { Length: > 0 })
            throw new MalformedFileException("The raw picture's shared JPEG tables have no SOI marker or end inside a segment.");
        using IByteSource stream = _jpegStart is null ? segment : new SharedTablesSource(_jpegStart, segment);
        if (stream.Length > codecBytes)
        {
            throw new ImageLimitExceededException(
                $"The JPEG stream at offset {offset} is {stream.Length} bytes; the limit leaves {codecBytes} to hold it."
            );
        }

        var codec = new JpegCodec();
        DecodeLimits limits = _codecLimits with { MaxDecompressedBytes = codecBytes - stream.Length };
        ImageInfo head = codec.Identify(stream, limits, _context.CancellationToken);
        CheckSamples(offset, head.Width, head.Height, head.PixelFormat.ChannelCount);
        int bits = _layout.BitsPerSample;
        if (bits is > 8 and < 16)
            bits = FrameDepth(head.BitsPerSample);
        ImageInfo info = DecodeWith(codec, stream, limits, bits);
        foreach (DecodeWarning warning in info.Warnings)
        {
            // The codec recovers from damaged data as libjpeg does, and the reference takes what it makes of it, but not a
            // stream that ends too early.
            if (warning.Code == JpegWarnings.Truncated)
                throw new MalformedFileException($"The JPEG stream at offset {offset} is cut short.");
        }
    }

    private void DecodeJpegXl(long offset, long length, long codecBytes)
    {
        using var stream = new SliceSource(_source, offset, length);
        var codec = new JpegXlCodec();
        DecodeLimits limits = _codecLimits with { MaxDecompressedBytes = codecBytes };
        JpegXlInfo info = codec.ReadInfo(stream, limits, _context.CancellationToken);
        int colours = info.ColorEncoding.ColorSpace == JpegXlColorSpace.Gray ? 1 : 3;
        CheckSamples(offset, info.Width, info.Height, colours + info.ExtraChannels.Count);

        // The file's levels are numbers of its own sample type, bytes, words or floats, and mean nothing for another. The
        // reference refuses such a stream too.
        bool isWide = _layout.BitsPerSample > 8;
        if (info.IsFloat != _isFloat || (!_isFloat && info.BitsPerSample > 8 != isWide))
        {
            throw new MalformedFileException(
                $"The JPEG XL stream at offset {offset} holds {Name(info.IsFloat, info.BitsPerSample)}, and the file states {Name(_isFloat, _layout.BitsPerSample)}."
            );
        }

        DecodeWith(codec, stream, limits, _isFloat ? 0 : FrameDepth(info.BitsPerSample));

        static string Name(bool isFloat, int bits) => $"{(isFloat ? "floats" : "integers")} of {bits} bits";
    }

    // The codecs' limits count pixels, whatever a pixel holds, and a codec may give its first row only when the whole stream
    // is decoded.
    private void CheckSamples(long offset, int width, int height, int channels)
    {
        if ((Int128)width * height * channels > _mostSamples)
        {
            throw new ImageLimitExceededException(
                $"The stream at offset {offset} holds {width}x{height} pixels of {channels} channels; its segment may hold {_mostSamples} samples."
            );
        }
    }

    // The codecs widen a stream of 9 to 15 bits to 16, but not one that declares 16: with a file of fewer bits its numbers
    // are the file's already. So the samples go back to the larger of the two depths.
    private int FrameDepth(int streamBits) => Math.Clamp(streamBits, _layout.BitsPerSample, 16);

    private ImageInfo DecodeWith(IImageCodec codec, IByteSource stream, DecodeLimits limits, int bits) =>
        codec.Decode(
            stream,
            new DecodeRequest { Limits = limits },
            new RawCodecSink(_placer, _samples, bits),
            _context.CancellationToken
        );

    private void Inflate(int segment, long offset, long length)
    {
        using var input = new TiffSegmentInput(_source, offset, length, false, $"Segment {segment}");
        Span<byte> header = stackalloc byte[2];
        if (input.Peek(header) == 2 && (header[1] & PresetDictionaryFlag) != 0)
            throw new MalformedFileException($"Segment {segment}'s Deflate data asks for a preset dictionary.");

        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        try
        {
            DecodeRows(zlib, _layout.Predictor);

            // One more byte takes the stream through its checksum, so that damage after the last row is found too.
            _ = zlib.ReadByte();
        }
        catch (InvalidDataException e)
        {
            throw new MalformedFileException($"Segment {segment}'s Deflate data does not decompress: {e.Message}", e);
        }
    }

    private void DecodeRows(Stream stream, int predictor)
    {
        int rowBytes = (int)RowBytes(_layout, _channels);
        long rowSamples = (long)_layout.SegmentWidth * _channels;
        int together = (_input.Length - RawSampleUnpacker.Slack) / rowBytes;
        while (!_placer.IsFull)
        {
            int rows = (int)Math.Min(together, _placer.Wanted / rowSamples);
            int wanted = rows * rowBytes;
            if (stream.ReadAtLeast(_input.AsSpan(0, wanted), wanted, throwOnEndOfStream: false) < wanted)
                return;

            for (int i = 0; i < rows; i++)
            {
                _context.CancellationToken.ThrowIfCancellationRequested();
                DecodeRow(i * rowBytes, rowBytes, predictor);
            }
        }
    }

    // The predictors of the DNG specification are those of TIFF with the sample 2 or 4 pixels to the left. Undoing one
    // leaves whole words little-endian.
    private void DecodeRow(int start, int rowBytes, int predictor)
    {
        int bits = _layout.BitsPerSample;
        bool littleEndian = _layout.LittleEndian;
        if (predictor != 1)
        {
            (int kind, int distance) = predictor switch
            {
                34892 => (2, 2),
                34893 => (2, 4),
                34894 => (3, 2),
                34895 => (3, 4),
                _ => (predictor, 1),
            };
            TiffPredictor.Apply(_input.AsSpan(start, rowBytes), kind, bits, distance * _channels, littleEndian, _scratch);
            littleEndian = true;
        }

        ReadOnlySpan<byte> row = _input.AsSpan(start, rowBytes + RawSampleUnpacker.Slack);
        int count = _layout.SegmentWidth * _channels;
        if (_isFloat)
        {
            Span<float> floats = MemoryMarshal.Cast<byte, float>(_samples.AsSpan())[..count];
            if (_layout.IntegersAsFloats)
                RawSampleUnpacker.DeepIntegers(row, bits, littleEndian, floats);
            else
                RawSampleUnpacker.Floats(row, bits, littleEndian, floats);
            _placer.Write<float>(floats);
        }
        else
        {
            Span<ushort> integers = MemoryMarshal.Cast<byte, ushort>(_samples.AsSpan())[..count];
            RawSampleUnpacker.Integers(row, bits, littleEndian, integers);
            _placer.Write<ushort>(integers);
        }
    }

    // Every read asks the token, because Deflate data may go on without giving a byte and its reader knows no token.
    private sealed class CancellableSource(IByteSource source, CancellationToken cancellationToken) : IByteSource
    {
        public long Length => source.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return source.ReadAt(offset, destination);
        }

        public void Dispose() { }
    }
}

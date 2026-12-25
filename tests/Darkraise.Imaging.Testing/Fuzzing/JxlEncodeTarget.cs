using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jxl-encode</c> target. An input that starts with <see cref="JpegMarker"/> is a JPEG for
/// <see cref="JpegXlCodec.TryRecompressJpeg"/>; its effort is 3 plus its length modulo 5. Any other input's first
/// <see cref="HeaderBytes"/> bytes choose a picture (<see cref="Choose"/>) for <see cref="JpegXlCodec.Encode"/>, and the
/// rest are the pixels, frame after frame, repeated when they run out.
/// </summary>
/// <remarks>
/// A run fails when:
/// <list type="bullet">
/// <item>a lossless file does not decode to exactly its frames, or a lossy one does not decode to as many frames of the
/// same size and format, with the same alpha;</item>
/// <item>a recompressed JPEG does not come back byte for byte from <see cref="JpegXlCodec.TryReconstructJpeg"/>, or the
/// file does not decode to a picture;</item>
/// <item>a refused JPEG left something in the output;</item>
/// <item>anything is thrown but an <c>ArgumentException</c> naming a <see cref="JpegXlEncoderOptions"/> property, or, for
/// a JPEG, the exceptions of a decoder (<see cref="Expected"/>). What goes wrong while a file is read back is an
/// <see cref="InvalidOperationException"/>.</item>
/// </list>
/// The JPEG is read under <see cref="JpegLimits"/>, whose 262,144 pixels bound the run; a picture has at most
/// <see cref="MaxPictureSamples"/> pixels in all its frames. The files are read back under the default limits.
/// An encode has no identify phase, so <c>IdentifyBudget</c> equals <c>BufferBudget</c>. The budgets are above what the
/// heaviest inputs of <c>JxlEncodeTargetTests</c> request; the heap ceiling leaves room for a Debug build, whose JIT
/// allocates on the heap the objects Release keeps on the stack.
/// </remarks>
public static class JxlEncodeTarget
{
    /// <summary>The first byte of a JPEG: the rest of the input is not a picture's then.</summary>
    public const byte JpegMarker = 0xFF;

    /// <summary>The bytes that choose the encode before a picture's pixels start.</summary>
    public const int HeaderBytes = 6;

    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before encoding.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most pixels of a picture's frames together.</summary>
    public const int MaxPictureSamples = 130_560;

    private const int FormatCount = 10;

    private static readonly string[] OptionNames =
    [
        nameof(JpegXlEncoderOptions.Distance),
        nameof(JpegXlEncoderOptions.Effort),
        nameof(JpegXlEncoderOptions.LoopCount),
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 16_777_216, IdentifyBudget: 268_435_456, BufferBudget: 268_435_456, HeapCeiling: 1_073_741_824);

    // Declared after Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } = TargetFor(Encode, Recompress);

    internal delegate void EncodePicture(
        IReadOnlyList<EncodeFrame> frames,
        Stream output,
        JpegXlEncoderOptions options,
        CancellationToken cancellationToken
    );

    internal delegate bool RecompressJpeg(
        IByteSource jpeg,
        Stream output,
        JpegXlEncoderOptions options,
        CancellationToken cancellationToken
    );

    /// <summary>The picture an input chooses, before its pixels are filled in.</summary>
    internal readonly record struct Choice(int Width, int Height, PixelFormat Format, int Frames, int Effort, bool Lossless)
    {
        public float Distance { get; init; }
        public int Orientation { get; init; }

        /// <summary>The options; throws the options' own <see cref="ArgumentOutOfRangeException"/> for an effort of 8 and
        /// for a distance outside their range.</summary>
        public JpegXlEncoderOptions Options() =>
            Lossless ? new() { Lossless = true, Effort = Effort } : new() { Distance = Distance, Effort = Effort };
    }

    /// <summary>
    /// Reads the header: byte 0 the width less one, to 255; byte 1 the height less one, and 256 more with byte 5's top
    /// bit; byte 2 the format (<c>% 10</c>) and the frame count (<c>/ 10 % 3</c> plus one, as many as
    /// <see cref="MaxPictureSamples"/> takes); byte 3 the effort (<c>% 6</c> plus 3, where 8 is refused) and lossless
    /// (<c>/ 6 % 2</c> is 0); byte 4 the distance in tenths, of which 0 and 200 up are refused; byte 5 the orientation
    /// (<c>% 8</c> plus one). Missing header bytes read as zero.
    /// </summary>
    internal static Choice Choose(ReadOnlySpan<byte> input)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        header.Clear();
        input[..Math.Min(HeaderBytes, input.Length)].CopyTo(header);
        int width = header[0] + 1;
        int height = header[1] + 1 + (header[5] >= 128 ? 256 : 0);
        int frames = Math.Min(header[2] / FormatCount % 3 + 1, Math.Max(1, MaxPictureSamples / (width * height)));
        return new Choice(width, height, FormatAt(header[2] % FormatCount), frames, 3 + header[3] % 6, header[3] / 6 % 2 == 0)
        {
            Distance = header[4] / 10f,
            Orientation = header[5] % 8 + 1,
        };
    }

    // A method, never a static array: under a campaign, instrumented code may run only once the fuzzer's trace map
    // exists, and PixelFormat is instrumented, so a static field of it would run in FuzzTargets' initializer.
    private static PixelFormat FormatAt(int index) =>
        index switch
        {
            0 => PixelFormat.Gray8,
            1 => PixelFormat.Gray16,
            2 => PixelFormat.GrayAlpha8,
            3 => PixelFormat.GrayAlpha16,
            4 => PixelFormat.Rgb8,
            5 => PixelFormat.Rgb16,
            6 => PixelFormat.Rgba8,
            7 => PixelFormat.Rgba16,
            8 => PixelFormat.Bgra8,
            _ => PixelFormat.Bgra16,
        };

    /// <summary>The limits a JPEG is read under.</summary>
    internal static DecodeLimits JpegLimits() => new() { MaxPixels = 262_144, MaxDecompressedBytes = 67_108_864 };

    /// <summary>The target with other encoders in place of the codec's, for the oracle's tests.</summary>
    internal static FuzzTarget TargetFor(EncodePicture encode, RecompressJpeg recompress) =>
        new(
            "jxl-encode",
            PngDecodeTarget.Prefixes,
            [
                .. JxlDecodeTarget.SourceFiles,
                "src/Darkraise/Imaging/Codecs/BufferSink.cs",
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Codecs/ExifOrientation.cs",
                "src/Darkraise/Imaging/Codecs/IPushEncodingCodec.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlEncodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            null,
            false,
            (input, context) => Run(input, context, encode, recompress),
            Expected
        );

    // A picture's run chooses nothing but the options, and only a JPEG is a file that can be malformed: Run turns a
    // FileFormatException of a picture into another exception.
    internal static bool Expected(Exception e) =>
        e is FileFormatException and not CodecFaultException
        || (e is ArgumentException argument && argument.ParamName is { } name && OptionNames.Contains(name));

    private static void Encode(
        IReadOnlyList<EncodeFrame> frames,
        Stream output,
        JpegXlEncoderOptions options,
        CancellationToken cancellationToken
    ) => new JpegXlCodec().Encode(frames, output, options, cancellationToken);

    private static bool Recompress(
        IByteSource jpeg,
        Stream output,
        JpegXlEncoderOptions options,
        CancellationToken cancellationToken
    ) => new JpegXlCodec().TryRecompressJpeg(jpeg, output, options, JpegLimits(), cancellationToken);

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context, EncodePicture encode, RecompressJpeg recompress)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        if (input.Span[0] == JpegMarker)
            RunJpeg(input, recompress, context.CancellationToken);
        else
            RunPicture(input.Span, encode, context.CancellationToken);
    }

    private static void RunJpeg(ReadOnlyMemory<byte> input, RecompressJpeg recompress, CancellationToken cancellationToken)
    {
        using IByteSource jpeg = ByteSource.FromMemory(input);
        using var output = new MemoryStream();
        var options = new JpegXlEncoderOptions { Effort = 3 + input.Length % 5 };
        if (!recompress(jpeg, output, options, cancellationToken))
        {
            if (output.Length != 0)
                throw new InvalidOperationException($"A refused JPEG left {output.Length} bytes.");
            return;
        }

        using IByteSource file = ByteSource.FromMemory(output.ToArray());
        ReadBack(() =>
        {
            using var back = new MemoryStream();
            if (!new JpegXlCodec().TryReconstructJpeg(file, back, new DecodeLimits(), cancellationToken))
                throw new InvalidOperationException("Read back: the file holds no JPEG.");
            if (!back.GetBuffer().AsSpan(0, (int)back.Length).SequenceEqual(input.Span))
                throw new InvalidOperationException("Read back: another JPEG than the one that went in.");
            foreach (Pixels.PixelBuffer picture in Decode(file, cancellationToken))
                picture.Dispose();
        });
    }

    private static void RunPicture(ReadOnlySpan<byte> input, EncodePicture encode, CancellationToken cancellationToken)
    {
        Choice choice = Choose(input);
        JpegXlEncoderOptions options = choice.Options();
        EncodeFrame[] frames = Frames(choice, input[Math.Min(HeaderBytes, input.Length)..]);
        using var output = new MemoryStream();
        try
        {
            encode(frames, output, options, cancellationToken);
        }
        catch (FileFormatException e)
        {
            throw new InvalidOperationException($"The encoder called a picture a bad file: {e.Message}", e);
        }

        using IByteSource file = ByteSource.FromMemory(output.ToArray());
        ReadBack(() => Compare(frames, Decode(file, cancellationToken), choice.Lossless));
    }

    private static void ReadBack(Action read)
    {
        try
        {
            read();
        }
        catch (Exception e) when (e is not (InvalidOperationException or OperationCanceledException))
        {
            throw new InvalidOperationException($"Read back: {e.GetType().Name}: {e.Message}", e);
        }
    }

    private static List<Pixels.PixelBuffer> Decode(IByteSource file, CancellationToken cancellationToken)
    {
        using var frames = new FrameBuffers();
        new JpegXlCodec().DecodeFrames(file, new DecodeRequest(), frames, cancellationToken);
        return frames.Take();
    }

    private static void Compare(EncodeFrame[] frames, List<Pixels.PixelBuffer> decoded, bool lossless)
    {
        try
        {
            if (decoded.Count != frames.Length)
                throw new InvalidOperationException($"Read back: {decoded.Count} frames of {frames.Length}.");
            for (int i = 0; i < frames.Length; i++)
            {
                Pixels.PixelBuffer expected = frames[i].Buffer;
                Pixels.PixelBuffer actual = decoded[i];
                if (
                    (actual.Width, actual.Height, actual.Format, actual.Orientation)
                    != (expected.Width, expected.Height, DecodedAs(expected.Format), expected.Orientation)
                )
                {
                    throw new InvalidOperationException(
                        $"Read back: frame {i} is {actual.Width}x{actual.Height} {actual.Format} at orientation {actual.Orientation}."
                    );
                }

                for (int y = 0; y < expected.Height; y++)
                {
                    if (!SameRow(expected, actual, y, lossless))
                        throw new InvalidOperationException($"Read back: row {y} of frame {i} is another one.");
                }
            }
        }
        finally
        {
            foreach (Pixels.PixelBuffer buffer in decoded)
                buffer.Dispose();
        }
    }

    // The codec decodes no BGRA: such a picture comes back as RGBA.
    private static PixelFormat DecodedAs(PixelFormat format) =>
        format == PixelFormat.Bgra8 ? PixelFormat.Rgba8
        : format == PixelFormat.Bgra16 ? PixelFormat.Rgba16
        : format;

    // A lossy file keeps the alpha, the last channel of a pixel.
    private static bool SameRow(Pixels.PixelBuffer expected, Pixels.PixelBuffer actual, int y, bool lossless)
    {
        ReadOnlySpan<byte> left = expected.GetRow(0, y);
        ReadOnlySpan<byte> right = actual.GetRow(0, y);
        if (lossless && expected.Format == actual.Format)
            return left.SequenceEqual(right);
        if (lossless)
            return SameSwappedRow(left, right, left.Length / expected.Width / 4);
        if (expected.Format.AlphaMode == AlphaMode.None)
            return true;
        int pixel = left.Length / expected.Width;
        int alpha = expected.Format.SampleType == SampleType.UInt16 ? 2 : 1;
        for (int x = pixel - alpha; x < left.Length; x += pixel)
        {
            if (!left.Slice(x, alpha).SequenceEqual(right.Slice(x, alpha)))
                return false;
        }

        return true;
    }

    // BGRA against RGBA: blue and red have each other's place.
    private static bool SameSwappedRow(ReadOnlySpan<byte> bgra, ReadOnlySpan<byte> rgba, int sampleBytes)
    {
        for (int at = 0; at < bgra.Length; at += sampleBytes)
        {
            int channel = at / sampleBytes % 4;
            int other =
                at
                + (
                    channel == 0 ? 2
                    : channel == 2 ? -2
                    : 0
                ) * sampleBytes;
            if (!bgra.Slice(at, sampleBytes).SequenceEqual(rgba.Slice(other, sampleBytes)))
                return false;
        }

        return bgra.Length == rgba.Length;
    }

    // Fills each frame row by row from the pixel bytes, repeating them from the start when they run out.
    private static EncodeFrame[] Frames(Choice choice, ReadOnlySpan<byte> pixels)
    {
        var frames = new EncodeFrame[choice.Frames];
        int next = 0;
        for (int f = 0; f < frames.Length; f++)
        {
            Pixels.PixelBuffer buffer = Pixels.PixelBuffer.Allocate(choice.Width, choice.Height, choice.Format);
            buffer.Orientation = choice.Orientation;
            for (int y = 0; y < choice.Height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                if (pixels.IsEmpty)
                {
                    row.Clear();
                    continue;
                }
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = pixels[next];
                    next = next + 1 == pixels.Length ? 0 : next + 1;
                }
            }
            frames[f] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(40 * f));
        }
        return frames;
    }

    private sealed class FrameBuffers : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public List<Pixels.PixelBuffer> Take() => [.. _sinks.Select(sink => sink.TakeBuffer())];

        public void Dispose()
        {
            foreach (BufferSink sink in _sinks)
                sink.Dispose();
        }
    }
}

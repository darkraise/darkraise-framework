using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Serving;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>heic-encode</c> target: the input's first <see cref="HeaderBytes"/> bytes choose the frame size (1 to 256 a
/// side), the pixel format (gray, or RGB with or without alpha, 8 or 16 bits), the bit depth, the search effort, both
/// qualities and the orientation; the rest are the pixels, repeated when they run out. The frame goes through
/// <see cref="HeicCodec.Encode"/> into memory, and <see cref="HeicCodec.Decode"/> reads the file back.
/// </summary>
/// <remarks>
/// A run fails when it throws anything but an <c>ArgumentException</c> naming a <see cref="HeicEncoderOptions"/>
/// property (<see cref="Expected"/>), when the file decodes to another size, format or orientation than the source's,
/// with a warning or not at all, when it runs past its deadline (libFuzzer's <c>-timeout=10</c> in a campaign,
/// <see cref="FuzzOracle.ReplayDeadline"/> on replay), or when the encode requests one buffer above its bound: the
/// HEIC row's working bytes per pixel times the frame's pixels, plus 4 MiB (<see cref="Bound"/>). The run checks the
/// file and that bound itself and throws <see cref="InvalidOperationException"/>. <c>MaxRequest</c> is the bound of the
/// largest frame. The other figures bound the run as a whole and are measured by <c>HeicEncodeTargetTests</c>' peak
/// input (256 a side, RGBA noise at quality 100):
/// <list type="bullet">
/// <item><c>IdentifyBudget</c> equals <c>BufferBudget</c>: an encode has no identify phase.</item>
/// <item><c>BufferBudget</c>, 16 MiB: every request of the run summed, the frame and the decode included; the peak input
/// requests 4.7 MiB.</item>
/// <item><c>HeapCeiling</c>, 1 GiB: in Release a run allocates at most 6 MiB on the heap, but a Debug build, whose JIT
/// allocates on the heap the objects Release keeps on the stack, allocates 481 MiB for the peak input.</item>
/// </list>
/// </remarks>
public static class HeicEncodeTarget
{
    /// <summary>The bytes that choose the encode before the pixels start.</summary>
    public const int HeaderBytes = 6;

    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before encoding.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The allowance above the per-pixel bound, for the container, the entropy coder and the tables.</summary>
    public const long FixedAllowance = 4 * 1024 * 1024;

    // Qualities 101 to 103 are outside HeicEncoderOptions' range, so a few inputs reach its ArgumentException.
    private const int QualityValues = 104;

    // One more alpha quality, 104, is none: the colour's.
    private const int AlphaQualityValues = QualityValues + 1;

    private const int FormatCount = 6;

    private static readonly int?[] Depths = [null, 8, 10];

    private static readonly string[] OptionNames =
    [
        nameof(HeicEncoderOptions.Quality),
        nameof(HeicEncoderOptions.AlphaQuality),
        nameof(HeicEncoderOptions.BitDepth),
    ];

    internal static IReadOnlyList<string> Prefixes { get; } =
    ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    internal static FuzzBudgets Budgets { get; } =
        new(
            MaxRequest: (long)(19.25 * 256 * 256) + FixedAllowance,
            IdentifyBudget: 16_777_216,
            BufferBudget: 16_777_216,
            HeapCeiling: 1_073_741_824
        );

    // Declared after Prefixes and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } = TargetFor(Encode);

    /// <summary>The encode an input chooses, before its pixels are filled in.</summary>
    internal readonly record struct Choice(int Width, int Height, PixelFormat Format, int Quality)
    {
        public int? AlphaQuality { get; init; }
        public int? BitDepth { get; init; }
        public bool Fast { get; init; }
        public int Orientation { get; init; }

        /// <summary>The options; throws the options' own <see cref="ArgumentOutOfRangeException"/> for a quality above 100.</summary>
        public HeicEncoderOptions Options() =>
            new()
            {
                Quality = Quality,
                AlphaQuality = AlphaQuality,
                BitDepth = BitDepth,
                Fast = Fast,
            };
    }

    /// <summary>
    /// Reads the header: byte 0 and 1 the width and height less one; byte 2 the format (<c>% 6</c>), the bit depth
    /// (<c>/ 6 % 3</c>: none, 8, 10) and the fast search (<c>/ 18 % 2</c>); byte 3 the quality (<c>% 104</c>); byte 4 the
    /// alpha quality (<c>% 105</c>, 104 for none); byte 5 the orientation (<c>% 8</c> plus one). Missing header bytes read
    /// as zero.
    /// </summary>
    internal static Choice Choose(ReadOnlySpan<byte> input)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        input[..Math.Min(HeaderBytes, input.Length)].CopyTo(header);
        int alpha = header[4] % AlphaQualityValues;
        return new Choice(header[0] + 1, header[1] + 1, FormatAt(header[2] % FormatCount), header[3] % QualityValues)
        {
            AlphaQuality = alpha == QualityValues ? null : alpha,
            BitDepth = Depths[header[2] / FormatCount % Depths.Length],
            Fast = header[2] / (FormatCount * Depths.Length) % 2 == 1,
            Orientation = (header[5] % 8) + 1,
        };
    }

    // A method, never a static array: under a campaign, instrumented code may run only once the fuzzer's trace map
    // exists, and PixelFormat is instrumented, so a static field of it would run in FuzzTargets' initializer.
    private static PixelFormat FormatAt(int index) =>
        index switch
        {
            0 => PixelFormat.Gray8,
            1 => PixelFormat.Gray16,
            2 => PixelFormat.Rgb8,
            3 => PixelFormat.Rgba8,
            4 => PixelFormat.Rgb16,
            _ => PixelFormat.Rgba16,
        };

    /// <summary>The largest single request an encode of <paramref name="options"/> at that size may make.</summary>
    internal static long Bound(int width, int height, HeicEncoderOptions options) =>
        (long)Math.Ceiling(ServingEncoderTable.For("heic", options).WorkingBytesPerPixel * width * height) + FixedAllowance;

    /// <summary>The target with <paramref name="encode"/> in place of <see cref="HeicCodec.Encode"/>, for the oracle's tests.</summary>
    internal static FuzzTarget TargetFor(Action<EncodeFrame, Stream, HeicEncoderOptions, CancellationToken> encode) =>
        new(
            "heic-encode",
            Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Serving/ServingEncoderTable.cs",
                .. HeicDecodeTarget.SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/HeicEncodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            null,
            false,
            (input, context) => Run(input, context, encode),
            Expected
        );

    // The target's options are the only argument it chooses: an ArgumentException from inside the encoder names another
    // parameter and fails.
    internal static bool Expected(Exception e) =>
        e is ArgumentException argument && argument.ParamName is { } name && OptionNames.Contains(name);

    private static void Encode(
        EncodeFrame frame,
        Stream output,
        HeicEncoderOptions options,
        CancellationToken cancellationToken
    ) => new HeicCodec().Encode([frame], output, options, cancellationToken);

    private static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Action<EncodeFrame, Stream, HeicEncoderOptions, CancellationToken> encode
    )
    {
        if (input.Length > MaxFileBytes)
            return;
        Choice choice = Choose(input.Span);
        HeicEncoderOptions options = choice.Options();
        using Pixels.PixelBuffer frame = Frame(choice, input.Span[Math.Min(HeaderBytes, input.Length)..]);
        long bound = Bound(choice.Width, choice.Height, options);

        using var output = new MemoryStream();
        long largest = 0;
        Action<long>? previous = AllocationHook.Requested;
        AllocationHook.Requested = bytes =>
        {
            previous?.Invoke(bytes);
            largest = Math.Max(largest, bytes);
        };
        Exception? error = null;
        try
        {
            encode(new EncodeFrame(frame), output, options, context.CancellationToken);
        }
        catch (Exception e)
        {
            error = e;
            throw;
        }
        finally
        {
            AllocationHook.Requested = previous;
            if (largest > bound)
            {
                // Thrown from finally on purpose: an over-bound request fails the run whatever the encode ended with.
#pragma warning disable CA2219
                throw new InvalidOperationException(
                    $"Bound: a request of {largest} bytes is above the encoder's bound of {bound} bytes for "
                        + $"{choice.Width}x{choice.Height}.",
                    error
                );
#pragma warning restore CA2219
            }
        }

        ReadBack(choice, frame, output.ToArray(), context.CancellationToken);
    }

    // The file is one HeicCodec decodes whole, at the source's size, channels and orientation and at the coded depth. The
    // encoder leaves an entirely opaque alpha out, so such a source reads back without one.
    private static void ReadBack(Choice choice, Pixels.PixelBuffer frame, byte[] file, CancellationToken cancellationToken)
    {
        var sink = new ContractSink(chooseBgra: false);
        ImageInfo info;
        try
        {
            info = new HeicCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Read back: the file does not decode: {e.Message}", e);
        }

        if (sink.Violation is string violation)
            throw new InvalidOperationException($"Read back: {violation}");
        int depth = choice.BitDepth ?? (choice.Format.SampleType == SampleType.UInt8 ? 8 : 10);
        var expected = (
            choice.Width,
            choice.Height,
            choice.Format.ColorModel,
            IsOpaque(frame, depth) ? AlphaMode.None : choice.Format.AlphaMode,
            depth,
            choice.Orientation
        );
        var actual = (
            info.Width,
            info.Height,
            info.PixelFormat.ColorModel,
            info.PixelFormat.AlphaMode,
            info.BitsPerSample,
            info.Orientation
        );
        if (expected != actual || info.Warnings.Count != 0)
            throw new InvalidOperationException(
                $"Read back: {actual} with {info.Warnings.Count} warnings, not {expected} with none."
            );
    }

    // Whether every alpha sample is the maximum once rounded to the coded depth.
    private static bool IsOpaque(Pixels.PixelBuffer frame, int depth)
    {
        if (frame.Format.AlphaMode == AlphaMode.None)
            return true;
        bool wide = frame.Format.SampleType == SampleType.UInt16;
        int channels = frame.Format.ChannelCount;
        int maximum = (1 << depth) - 1;
        for (int y = 0; y < frame.Height; y++)
        {
            ReadOnlySpan<byte> row = frame.GetRow(0, y);
            for (int x = 0; x < frame.Width; x++)
            {
                int at = (x * channels) + channels - 1;
                double alpha = wide ? BitConverter.ToUInt16(row[(at * 2)..]) / 65535.0 : row[at] / 255.0;
                if ((int)((alpha * maximum) + 0.5) < maximum)
                    return false;
            }
        }

        return true;
    }

    // Fills the frame row by row from the pixel bytes, repeating them from the start when they run out.
    private static Pixels.PixelBuffer Frame(Choice choice, ReadOnlySpan<byte> pixels)
    {
        Pixels.PixelBuffer buffer = Pixels.PixelBuffer.Allocate(choice.Width, choice.Height, choice.Format);
        buffer.Orientation = choice.Orientation;
        int next = 0;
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

        return buffer;
    }
}

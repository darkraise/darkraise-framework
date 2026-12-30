using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Serving;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>avif-encode</c> target: the input's first <see cref="HeaderBytes"/> bytes choose the frame size (1 to 256 a
/// side), the pixel format (gray or RGB, with or without alpha, 8 or 16 bits), the bit depth, layout, matrix, range,
/// quality, speed, lossless and the frame count (1 to 3); the rest are the pixels, frame after frame, repeated when
/// they run out. The frames go through <see cref="AvifCodec.Encode"/> into memory.
/// </summary>
/// <remarks>
/// The oracle (spec section 7) fails a run that throws anything but an <c>ArgumentException</c> naming an
/// <see cref="AvifEncoderOptions"/> property (<see cref="Expected"/>), that runs past its deadline (libFuzzer's
/// <c>-timeout=10</c> in a campaign, <see cref="FuzzOracle.ReplayDeadline"/> on replay), or that requests one buffer
/// above the encoder's bound: the AVIF row's working bytes per pixel times the frame's pixels, plus 4 MiB
/// (<see cref="Bound"/>). The run checks that bound itself, since it depends on the input, and throws
/// <see cref="InvalidOperationException"/> naming it; <c>MaxRequest</c> is the bound of the largest frame. The other
/// figures bound the run as a whole and are measured by <c>AvifEncodeTargetTests</c>' peak input (three frames of 256 a
/// side):
/// <list type="bullet">
/// <item><c>IdentifyBudget</c> equals <c>BufferBudget</c>: an encode has no identify phase.</item>
/// <item><c>BufferBudget</c>, 128 MiB: every request of the run summed, the input frames included; the heaviest
/// measured input (RGBA, 4:4:4, quality 89, speed 6) requests 43 MiB.</item>
/// <item><c>HeapCeiling</c>, 4 GiB: in Release the measured runs allocate at most 80 MiB on the heap, but a Debug build,
/// whose JIT allocates on the heap the objects Release keeps on the stack, allocates 1.8 GiB for the same input.</item>
/// </list>
/// </remarks>
public static class AvifEncodeTarget
{
    /// <summary>The bytes that choose the encode before the pixels start.</summary>
    public const int HeaderBytes = 6;

    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before encoding.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The allowance above the per-pixel bound, for the container, the entropy coder and the tables.</summary>
    public const long FixedAllowance = 4 * 1024 * 1024;

    // Qualities 101 to 103 are outside AvifEncoderOptions' range, so a few inputs reach its ArgumentException.
    private const int QualityValues = 104;

    private const int FormatCount = 6;

    private static readonly int?[] Depths = [null, 8, 10, 12];

    private static readonly string[] OptionNames =
    [
        nameof(AvifEncoderOptions.Quality),
        nameof(AvifEncoderOptions.AlphaQuality),
        nameof(AvifEncoderOptions.Speed),
        nameof(AvifEncoderOptions.BitDepth),
        nameof(AvifEncoderOptions.Subsampling),
        nameof(AvifEncoderOptions.Matrix),
        nameof(AvifEncoderOptions.LoopCount),
    ];

    internal static IReadOnlyList<string> Prefixes { get; } =
    ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    internal static FuzzBudgets Budgets { get; } =
        new(
            MaxRequest: (long)(91.25 * 256 * 256) + FixedAllowance,
            IdentifyBudget: 134_217_728,
            BufferBudget: 134_217_728,
            HeapCeiling: 4_294_967_296
        );

    // Declared after Prefixes and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } = TargetFor(Encode);

    /// <summary>The encode an input chooses, before its pixels are filled in.</summary>
    internal readonly record struct Choice(int Width, int Height, PixelFormat Format, int Frames, int Quality, int Speed)
    {
        public int? BitDepth { get; init; }
        public ChromaSubsampling Subsampling { get; init; }
        public AvifMatrix Matrix { get; init; }
        public bool FullRange { get; init; }
        public bool Lossless { get; init; }

        /// <summary>The options; throws the options' own <see cref="ArgumentOutOfRangeException"/> for a quality above 100.</summary>
        public AvifEncoderOptions Options() =>
            new()
            {
                Quality = Quality,
                Speed = Speed,
                BitDepth = BitDepth,
                Subsampling = Subsampling,
                Matrix = Matrix,
                FullRange = FullRange,
                Lossless = Lossless,
            };
    }

    /// <summary>
    /// Reads the header: byte 0 and 1 the width and height less one; byte 2 the format (<c>% 6</c>) and the bit depth
    /// (<c>/ 6 % 4</c>: none, 8, 10, 12); byte 3 the subsampling (<c>% 3</c>), matrix (<c>/ 3 % 4</c>), range
    /// (<c>/ 12 % 2</c>) and lossless (<c>/ 24 % 2</c>); byte 4 the quality (<c>% 104</c>); byte 5 the speed (<c>% 2</c>:
    /// 6 or 9) and the frame count (<c>/ 2 % 3</c> plus one). Missing header bytes read as zero.
    /// </summary>
    internal static Choice Choose(ReadOnlySpan<byte> input)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        input[..Math.Min(HeaderBytes, input.Length)].CopyTo(header);
        return new Choice(
            header[0] + 1,
            header[1] + 1,
            FormatAt(header[2] % FormatCount),
            header[5] / 2 % 3 + 1,
            header[4] % QualityValues,
            header[5] % 2 == 0 ? 6 : 9
        )
        {
            BitDepth = Depths[header[2] / FormatCount % Depths.Length],
            Subsampling = (ChromaSubsampling)(header[3] % 3),
            Matrix = (AvifMatrix)(header[3] / 3 % 4),
            FullRange = header[3] / 12 % 2 == 0,
            Lossless = header[3] / 24 % 2 == 1,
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
    internal static long Bound(int width, int height, AvifEncoderOptions options) =>
        (long)Math.Ceiling(ServingEncoderTable.For("avif", options).WorkingBytesPerPixel * width * height) + FixedAllowance;

    /// <summary>The target with <paramref name="encode"/> in place of <see cref="AvifCodec.Encode"/>, for the oracle's tests.</summary>
    internal static FuzzTarget TargetFor(
        Action<IReadOnlyList<EncodeFrame>, Stream, AvifEncoderOptions, CancellationToken> encode
    ) =>
        new(
            "avif-encode",
            Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Avif",
                "src/Darkraise/Imaging/Codecs/Heif/Writing",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
                "src/Darkraise/Imaging/Codecs/CodecCheckpoints.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Codecs/ExifOrientation.cs",
                "src/Darkraise/Imaging/Codecs/IImageCodec.cs",
                "src/Darkraise/Imaging/Codecs/IPixelSink.cs",
                "src/Darkraise/Imaging/Codecs/IPushEncodingCodec.cs",
                "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
                "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
                "src/Darkraise/Imaging/Pixels",
                "src/Darkraise/Imaging/Primitives",
                "src/Darkraise/Imaging/Serving/ServingEncoderTable.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/AvifEncodeTarget.cs",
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

    // Spec section 7: only an invalid option may end the run, and the target's options are the only argument it
    // chooses; an ArgumentException from inside the encoder names another parameter and fails.
    internal static bool Expected(Exception e) =>
        e is ArgumentException argument && argument.ParamName is { } name && OptionNames.Contains(name);

    private static void Encode(
        IReadOnlyList<EncodeFrame> frames,
        Stream output,
        AvifEncoderOptions options,
        CancellationToken cancellationToken
    ) => new AvifCodec().Encode(frames, output, options, cancellationToken);

    private static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Action<IReadOnlyList<EncodeFrame>, Stream, AvifEncoderOptions, CancellationToken> encode
    )
    {
        if (input.Length > MaxFileBytes)
            return;
        Choice choice = Choose(input.Span);
        AvifEncoderOptions options = choice.Options();
        EncodeFrame[] frames = Frames(choice, input.Span[Math.Min(HeaderBytes, input.Length)..]);
        long bound = Bound(choice.Width, choice.Height, options);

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
            using var output = new MemoryStream();
            encode(frames, output, options, context.CancellationToken);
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
    }

    // Fills each frame row by row from the pixel bytes, repeating them from the start when they run out.
    private static EncodeFrame[] Frames(Choice choice, ReadOnlySpan<byte> pixels)
    {
        var frames = new EncodeFrame[choice.Frames];
        int next = 0;
        for (int f = 0; f < frames.Length; f++)
        {
            Pixels.PixelBuffer buffer = Pixels.PixelBuffer.Allocate(choice.Width, choice.Height, choice.Format);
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
            frames[f] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100));
        }
        return frames;
    }
}

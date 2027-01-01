using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>serving</c> target: the whole input is a source file of any format, served as three outputs (a WebP of 64
/// Fit keeping every metadata block, a JPEG of 32 Cover and an animated GIF of 48 Fit) under a 16 MiB memory budget and header caps of 4,096 pixels
/// a side and 64 frames; an AVIF source under <c>avif-decode</c>'s limits (<see cref="AvifDecodeTarget.Limits"/>) and
/// the same side caps; a JPEG XL source under <c>jxl-decode</c>'s limits (<see cref="JxlDecodeTarget.Limits"/>), the
/// same side caps and 3 frames.
/// </summary>
/// <remarks>
/// The oracle (spec section 7) fails a run that throws outside section 3's list (<see cref="Expected"/>), that runs
/// past its deadline (libFuzzer's <c>-timeout=10</c> in a campaign, <see cref="FuzzOracle.ReplayDeadline"/> on replay),
/// or that requests a single buffer above the budget through <c>AllocationHook</c>: <c>MaxRequest</c> is the
/// 16 MiB budget. The other three figures bound the run as a whole, which the budget does not, since a serve returns
/// what it rents before it rents again:
/// <list type="bullet">
/// <item><c>IdentifyBudget</c> equals <c>BufferBudget</c>: Serve identifies inside the run, so the target cannot mark
/// the end of that phase.</item>
/// <item><c>BufferBudget</c>, 64 MiB: every request of the run summed. The peak input of
/// <c>ServingTargetTests</c> (64 frames of 256 a side, the most the budget admits) requests under 5 MiB, and the seeds
/// under 1 MiB. A JPEG XL frame requests and gives back its planes band by band, about 110 bytes a pixel, and the
/// serve's budget, its histograms charged, admits frames up to about 408 a side, so a JPEG XL source is held to 3
/// frames: its peak input (<c>seeds/jxl-peak.jxl</c>, three such frames) requests 55 MB; four frames of 384 a side
/// requested 64.8 MB.</item>
/// <item><c>HeapCeiling</c>, 512 MiB: the requests, plus what the decoders, resamplers and encoders allocate on the heap
/// across the frames; the measured runs peak near 66 MiB.</item>
/// </list>
/// </remarks>
public static class ServingTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before Serving.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The serve's memory budget, and the largest single allocation request a run may make.</summary>
    public const long MemoryBudget = 16_777_216;

    internal static IReadOnlyList<string> Prefixes { get; } =
    [
        "Darkraise.Imaging.Serving",
        "Darkraise.Imaging.Codecs",
        "Darkraise.Imaging.Pixels",
        "Darkraise.Imaging.Resampling",
        "Darkraise.Imaging.Color",
        "Darkraise.Imaging.Metadata",
        "Darkraise.Imaging.Primitives",
        "Darkraise.IO",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: MemoryBudget, IdentifyBudget: 67_108_864, BufferBudget: 67_108_864, HeapCeiling: 536_870_912);

    // Declared after Prefixes and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } = TargetFor(Serve);

    /// <summary>The target with <paramref name="serve"/> in place of <see cref="ImageServer.Serve"/>, for the oracle's tests.</summary>
    internal static FuzzTarget TargetFor(Action<IByteSource, ServeRequest, CancellationToken> serve) =>
        new(
            "serving",
            Prefixes,
            [
                "src/Darkraise/Imaging/Serving",
                "src/Darkraise/Imaging/Codecs",
                "src/Darkraise/Imaging/Pixels",
                "src/Darkraise/Imaging/Primitives",
                "src/Darkraise/Imaging/Resampling",
                "src/Darkraise/Imaging/Color",
                "src/Darkraise/Imaging/Metadata",
                "src/Darkraise/IO",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ServingTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/AvifDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "serving.dict",
            false,
            (input, context) => Run(input, context, serve),
            Expected
        );

    // An AVIF source is served under avif-decode's limits, so its decode stays inside the deadline as there; a JPEG XL
    // source under jxl-decode's, with 3 frames so the run's summed requests stay inside BufferBudget.
    internal static DecodeLimits Limits(ReadOnlySpan<byte> input) =>
        new AvifCodec().Sniff(input) ? AvifDecodeTarget.Limits() with { MaxWidth = 4096, MaxHeight = 4096 }
        : new JpegXlCodec().Sniff(input) ? JxlDecodeTarget.Limits() with { MaxWidth = 4096, MaxHeight = 4096, MaxFrames = 3 }
        : DecodeLimits.Default with { MaxWidth = 4096, MaxHeight = 4096, MaxFrames = 64 };

    // Spec section 3: what Serve lets out, less CodecFaultException. Section 3 lists it, but Serving raises it only
    // around an exception of no expected type from a codec it drives (a NullReferenceException or an
    // IndexOutOfRangeException in a push session), so here it fails, as in the default oracle. An ArgumentException is
    // the request's, and this target's request is valid, so only one naming the request passes. Section 3's
    // IOException comes from the source or a destination, which are all in memory here: one that escapes is a
    // decoder's untyped EndOfStreamException, so it fails.
    internal static bool Expected(Exception e) =>
        (e is FileFormatException and not CodecFaultException)
        || e is OperationCanceledException
        || (e.GetType() == typeof(ArgumentException) && ((ArgumentException)e).ParamName == "request");

    private static void Serve(IByteSource source, ServeRequest request, CancellationToken cancellationToken) =>
        ImageServer.Serve(source, request, null, cancellationToken);

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and Serving are instrumented.
    private static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Action<IByteSource, ServeRequest, CancellationToken> serve
    )
    {
        if (input.Length > MaxFileBytes)
            return;
        using var webp = new MemoryStream();
        using var jpeg = new MemoryStream();
        using var gif = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs =
            [
                new ServeOutput
                {
                    Destination = webp,
                    FormatId = "webp",
                    Size = new SizeI(64, 64),
                    Mode = ResizeMode.Fit,
                    Metadata = MetadataScope.All,
                },
                new ServeOutput
                {
                    Destination = jpeg,
                    FormatId = "jpeg",
                    Size = new SizeI(32, 32),
                    Mode = ResizeMode.Cover,
                },
                new ServeOutput
                {
                    Destination = gif,
                    FormatId = "gif",
                    Size = new SizeI(48, 48),
                    Mode = ResizeMode.Fit,
                    Animate = true,
                },
            ],
            MemoryBudget = MemoryBudget,
            Limits = Limits(input.Span),
            // TGA has no signature; the registry tries the hint only after every codec's sniff declined.
            ExtensionHint = ".tga",
        };
        using IByteSource source = ByteSource.FromMemory(input);
        serve(source, request, context.CancellationToken);
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>avif-decode</c> target: a selector byte, then the file. <c>selector % 3</c> picks the native format, a BGRA
/// choice or the top-left-quarter region; <c>(selector / 3) % 2</c> applies film grain (the seeds' selectors 3, 4 and 5
/// do); <c>selector / 6</c> even
/// decodes every frame through <see cref="AvifCodec.DecodeFrames"/>, odd decodes frame <c>(selector / 12) %
/// FrameCount</c> alone. A frame sink's contract violation, a decode of every frame that delivers another number of
/// frames than Identify reported, or a decode whose frame count, animation or pixel format differs from Identify's, ends
/// the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The limits are D14's: <see cref="DecodeLimits.MaxPixels"/> 1,048,576, <see cref="DecodeLimits.MaxFrames"/> 4,
/// <see cref="DecodeLimits.MaxItems"/> 64, <see cref="DecodeLimits.MaxItemBytes"/> and
/// <see cref="DecodeLimits.MaxInputBytes"/> 1 MiB and <see cref="DecodeLimits.MaxDecompressedBytes"/> 64 MiB. Every
/// plane, reference picture and canvas of a call is charged to its budget against the 64 MiB before it is allocated,
/// and a temporal unit's charge is refunded once its frame is copied out, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the largest request is one plane of at most <c>MaxPixels</c> 16-bit samples
/// (aligned, about 2 MiB) or a delivered band, at most <c>MaxPixels</c> times 8 bytes.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify reads the payloads it parses (at most <c>MaxInputBytes</c>) and decodes
/// no tile.</item>
/// <item><c>BufferBudget</c>, 768 MiB: requests are summed over the run, and each of the four frames' colour and alpha
/// units may request up to the 64 MiB the budget admits, besides the delivered bands.</item>
/// <item><c>HeapCeiling</c>, 1 GiB: the requests, plus the AV1 decoder's own tables and the container's records.</item>
/// </list>
/// Measured in Release on 2026-12-17: <c>fuzz-worst.avif</c>, four 1024x1024 key frames at 12 bits in 4:2:2 with alpha
/// and loop restoration, one frame a sample, 584,424 bytes, ran in 1.3 to 1.4 s with every frame decoded and requested
/// 119 MB (122 MB on the heap). Heavier inputs are refused before they cost more: the same frames in 4:4:4 (48 MB of
/// working memory a frame) or with two frames a sample exceed the 64 MiB charge in 0.4 to 1.2 s, and larger files
/// exceed <c>MaxInputBytes</c>.
/// </remarks>
public static class AvifDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before each decode with <c>"frames"</c> and -1, or <c>"frame"</c> and the frame index.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/Avif",
        "src/Darkraise/Imaging/Codecs/Heif",
        "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
        "src/Darkraise/Imaging/Codecs/CicpColour.cs",
        "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
        "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
        "src/Darkraise/Imaging/Codecs/CodecCheckpoints.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
        "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
        "src/Darkraise/Imaging/Codecs/DecodeWarning.cs",
        "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
        "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
        "src/Darkraise/Imaging/Codecs/ExifOrientation.cs",
        "src/Darkraise/Imaging/Codecs/IFormatChoosingSink.cs",
        "src/Darkraise/Imaging/Codecs/IFrameSink.cs",
        "src/Darkraise/Imaging/Codecs/IImageCodec.cs",
        "src/Darkraise/Imaging/Codecs/IPixelSink.cs",
        "src/Darkraise/Imaging/Codecs/IPushEncodingCodec.cs",
        "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
        "src/Darkraise/Imaging/Codecs/ImageHeader.cs",
        "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
        "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
        "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
        "src/Darkraise/Imaging/Primitives/Geometry.cs",
        "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
        "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
        "src/Darkraise/Imaging/Pixels/PixelConverter.cs",
        "src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs",
        "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
        "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
        "src/Darkraise/Imaging/Pixels/LaneBlock.cs",
        "src/Darkraise/Imaging/Pixels/SimdOps.cs",
        "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        "src/Darkraise/Imaging/Pixels/YCbCrMatrix.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/IO/Containers/ContainerCheckpoints.cs",
        "src/Darkraise/IO/Containers/ContainerLimits.cs",
        "src/Darkraise/IO/Containers/HeifItem.cs",
        "src/Darkraise/IO/Containers/HeifMeta.cs",
        "src/Darkraise/IO/Containers/IsoBmffReader.cs",
        "src/Darkraise/IO/Containers/IsoTrack.cs",
        "src/Darkraise/IO/Containers/TiffIfdWriter.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 16_777_216, IdentifyBudget: 8_388_608, BufferBudget: 805_306_368, HeapCeiling: 1_073_741_824);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } = TargetFor(static () => new AvifCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "avif-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/AvifDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "avif-decode.dict",
            false,
            (input, context) => Run(input, context, createCodec)
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context, Func<IImageCodec> createCodec)
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        int mode = selector % 3;
        bool grain = (selector / 3) % 2 == 1;
        bool everyFrame = (selector / 6) % 2 == 0;
        ReadOnlyMemory<byte> file = input[1..];

        ContractSink sink = context.UseSink(chooseBgra: mode == 1);
        IImageCodec codec = createCodec();
        if (!codec.Sniff(file.Span))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();
        int frameCount = Math.Max(1, info.FrameCount ?? 1);
        int? frame = everyFrame ? null : (selector / 12) % frameCount;
        var request = new DecodeRequest
        {
            Limits = limits,
            ApplyFilmGrain = grain,
            Region = mode == 2 ? new Primitives.RectI(0, 0, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2)) : null,
            Frame = frame ?? 0,
        };

        ImageInfo decoded;
        if (frame is null)
        {
            RunHook?.Invoke("frames", -1);
            var frames = new FrameSinks(sink, chooseBgra: mode == 1);
            try
            {
                decoded = codec.DecodeFrames(source, request, frames, context.CancellationToken);
            }
            finally
            {
                frames.ThrowIfViolated();
            }
            frames.ThrowIfCountDiffers(frameCount);
        }
        else
        {
            RunHook?.Invoke("frame", frame.Value);
            decoded = codec.Decode(source, request, sink, context.CancellationToken);
        }
        Agree(info, decoded);
    }

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxPixels = 1_048_576,
            MaxFrames = 4,
            MaxItems = 64,
            MaxItemBytes = 1_048_576,
            MaxInputBytes = 1_048_576,
            MaxDecompressedBytes = 67_108_864,
        };

    private static void Agree(ImageInfo identified, ImageInfo decoded)
    {
        if (decoded.FrameCount != identified.FrameCount)
            throw new InvalidOperationException(
                $"Decode reported {decoded.FrameCount} frames where Identify reported {identified.FrameCount}."
            );
        if (!Equals(decoded.Animation, identified.Animation))
            throw new InvalidOperationException("Decode reported an animation different from Identify's.");
        if (decoded.PixelFormat != identified.PixelFormat)
            throw new InvalidOperationException(
                $"Decode reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
    }

    // A ContractSink refuses a second Begin, so each frame gets its own: the first frame begun gets the run's sink,
    // which the oracle checks itself, and the later ones are checked here. A copy of WebPDecodeTarget's: sharing it
    // would put this file in webp-decode's hashed sources and ask for a new webp-decode campaign.
    private sealed class FrameSinks(ContractSink first, bool chooseBgra) : IFrameSink
    {
        private readonly List<(int Index, ContractSink Sink)> _later = [];
        private int _begun;
        private string? _violation;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index != _begun)
                _violation ??= $"BeginFrame({index}) where frame {_begun} was due.";
            if (_begun++ == 0)
                return first;
            var sink = new ContractSink(chooseBgra);
            _later.Add((index, sink));
            return sink;
        }

        // Only after a decode that returned: a refused file may stop at any frame.
        public void ThrowIfCountDiffers(int frameCount)
        {
            if (_begun != frameCount)
                throw new InvalidOperationException(
                    $"DecodeFrames delivered {_begun} frames where Identify reported {frameCount}."
                );
        }

        public void ThrowIfViolated()
        {
            if (_violation is not null)
                throw new InvalidOperationException(_violation);
            foreach (var (index, sink) in _later)
            {
                if (sink.Violation is string violation)
                    throw new InvalidOperationException($"Frame {index}: {violation}");
            }
        }
    }
}

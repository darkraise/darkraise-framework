using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>dds-decode</c> target: a selector byte, then the file. An even selector decodes every sub-image through
/// <c>DecodeFrames</c>; an odd one decodes frame <c>(selector / 2) % FrameCount</c> alone. A frame sink's contract
/// violation, or a decode whose frame count or pixel format differs from Identify's, ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The layout walk refuses a file whose sub-images need more bytes than it holds before any pixel is decoded, so every
/// sub-image decoded is backed by its stored bytes in the 1 MiB input, and no format decodes to more than eight times
/// its stored size (BC1 and BC6H):
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 4 MiB: each sub-image decodes in bands of at most 4 MiB of input and 4 MiB of output; the
/// widest row the limits admit (16,384 float pixels, 256 KiB) fits a band.</item>
/// <item><c>IdentifyBudget</c>, 1 MiB: Identify reads the 148-byte header into the stack and requests nothing.</item>
/// <item><c>BufferBudget</c>, 16 MiB: each band is clamped to its sub-image, so the input bands sum to at most the
/// 1 MiB input and the output bands to at most 8 MiB.</item>
/// <item><c>HeapCeiling</c>, 64 MiB: the pool's first 4 MiB arrays, plus the sub-image lists each decode reads again
/// (at most <see cref="DecodeLimits.MaxFrames"/> entries) and the per-frame sinks.</item>
/// </list>
/// </remarks>
public static class DdsDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before each decode with <c>"frames"</c> and -1, or <c>"frame"</c> and the frame index.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new DdsCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "dds-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Dds",
                "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
                "src/Darkraise/Imaging/Codecs/DecodeWarning.cs",
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Codecs/IFormatChoosingSink.cs",
                "src/Darkraise/Imaging/Codecs/IFrameSink.cs",
                "src/Darkraise/Imaging/Codecs/IImageCodec.cs",
                "src/Darkraise/Imaging/Codecs/IPixelSink.cs",
                "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageHeader.cs",
                "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
                "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/DdsDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 4_194_304, IdentifyBudget: 1_048_576, BufferBudget: 16_777_216, HeapCeiling: 67_108_864),
            "dds-decode.dict",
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
        ReadOnlyMemory<byte> file = input[1..];

        ContractSink sink = context.UseSink(chooseBgra: false);
        IImageCodec codec = createCodec();
        if (!codec.Sniff(file.Span))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();
        int frameCount = Math.Max(1, info.FrameCount ?? 1);

        ImageInfo decoded;
        if (selector % 2 == 0)
        {
            RunHook?.Invoke("frames", -1);
            var frames = new FrameSinks(sink);
            try
            {
                decoded = codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, frames, context.CancellationToken);
            }
            finally
            {
                frames.ThrowIfViolated();
            }
            if (frames.Begun != frameCount)
                throw new InvalidOperationException(
                    $"DecodeFrames delivered {frames.Begun} frames where Identify reported {frameCount}."
                );
        }
        else
        {
            int frame = (selector / 2) % frameCount;
            RunHook?.Invoke("frame", frame);
            decoded = codec.Decode(source, new DecodeRequest { Limits = limits, Frame = frame }, sink, context.CancellationToken);
        }
        Agree(info, decoded);
    }

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 16,
            MaxDecompressedBytes = 67_108_864,
        };

    private static void Agree(ImageInfo identified, ImageInfo decoded)
    {
        if (decoded.FrameCount != identified.FrameCount)
            throw new InvalidOperationException(
                $"Decode reported {decoded.FrameCount} frames where Identify reported {identified.FrameCount}."
            );
        if (decoded.PixelFormat != identified.PixelFormat)
            throw new InvalidOperationException(
                $"Decode reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
        if (decoded.Width != identified.Width || decoded.Height != identified.Height)
            throw new InvalidOperationException(
                $"Decode reported {decoded.Width}x{decoded.Height} where Identify reported {identified.Width}x{identified.Height}."
            );
    }

    // A ContractSink refuses a second Begin, so each frame gets its own: the first frame begun gets the run's sink,
    // which the oracle checks itself, and the later ones are checked here. GifDecodeTarget keeps its own copy: its file
    // is in gif-decode's hashed sources, so sharing this class would ask for a new gif-decode campaign.
    private sealed class FrameSinks(ContractSink first) : IFrameSink
    {
        private readonly List<(int Index, ContractSink Sink)> _later = [];
        private string? _violation;

        public int Begun { get; private set; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index != Begun)
                _violation ??= $"BeginFrame({index}) where frame {Begun} was due.";
            if (delay != TimeSpan.Zero)
                _violation ??= $"BeginFrame({index}) carried a delay of {delay} for a texture's sub-image.";
            if (Begun++ == 0)
                return first;
            var sink = new ContractSink(chooseBgra: false);
            _later.Add((index, sink));
            return sink;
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

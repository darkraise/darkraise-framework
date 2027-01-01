using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>gif-decode</c> target: a selector byte, then the file. An even selector decodes every frame; an odd one
/// decodes frame <c>(selector / 2) % FrameCount</c> alone. A frame sink's contract violation, or a decode whose frame
/// count, animation or pixel format differs from Identify's, ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The walk refuses a canvas or frame of more than <see cref="DecodeLimits.MaxPixels"/> (4,194,304), and the decoder
/// charges the canvas (4 bytes a pixel), its restore copy and every composited frame's area against
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> (64 MiB) before it allocates or decodes them, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the canvas is at most 16 MiB, and the restore copy and the delivery band are at
/// most one canvas; the walk's largest request is a metadata buffer of at most twice the 1 MiB input.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: the walk requests its colour tables (at most 768 bytes each) and grows the XMP and
/// ICC buffers by doubling, at most twice the input in all.</item>
/// <item><c>BufferBudget</c>, 64 MiB: two walks (Identify, then the decode's own, 16 MiB), the canvas, the copy and a
/// band (48 MiB).</item>
/// <item><c>HeapCeiling</c>, 128 MiB: the requests, plus each frame's row buffer, the walk window and the records and
/// warnings no request covers. The measured seeds peak near 23 MiB.</item>
/// </list>
/// </remarks>
public static class GifDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before each decode with <c>"frames"</c> and -1, or <c>"frame"</c> and the frame index.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new GifCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "gif-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Gif",
                "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
                "src/Darkraise/Imaging/Codecs/CanvasDelivery.cs",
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
                "src/Darkraise/IO/Compression/LzwDecoder.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/GifDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 16_777_216,
                IdentifyBudget: 8_388_608,
                BufferBudget: 67_108_864,
                HeapCeiling: 134_217_728
            ),
            "gif-decode.dict",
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
        if (!Equals(decoded.Animation, identified.Animation))
            throw new InvalidOperationException("Decode reported an animation different from Identify's.");
        if (decoded.PixelFormat != identified.PixelFormat)
            throw new InvalidOperationException(
                $"Decode reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
    }

    // A ContractSink refuses a second Begin, so each frame gets its own: the first frame begun gets the run's sink,
    // which the oracle checks itself, and the later ones are checked here. PngDecodeTarget keeps its own copy: its file
    // is in png-decode's hashed sources, so sharing this class would ask for a new png-decode campaign.
    private sealed class FrameSinks(ContractSink first) : IFrameSink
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

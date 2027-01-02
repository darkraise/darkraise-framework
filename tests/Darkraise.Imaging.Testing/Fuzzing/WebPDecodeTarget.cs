using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>webp-decode</c> target: a selector byte, then the file. An even selector decodes every frame; an odd one
/// decodes frame <c>(selector / 2) % FrameCount</c> alone. A frame sink's contract violation, a decode of every frame
/// that delivers another number of frames than Identify reported, or a decode whose frame count, animation or pixel
/// format differs from Identify's, ends the run with an <see cref="InvalidOperationException"/>, outside the expected
/// set.
/// </summary>
/// <remarks>
/// The walk refuses a canvas or frame of more than <see cref="DecodeLimits.MaxPixels"/> (4,194,304) and a file of more
/// than <see cref="DecodeLimits.MaxFrames"/> (16) frames, and the decoder charges the canvas (4 bytes a pixel) and then
/// each frame's rectangle, cumulatively, against <see cref="DecodeLimits.MaxDecompressedBytes"/> (64 MiB) before it
/// allocates or decodes them; a frame's working buffers are charged on top, and their charge ends with the frame, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the canvas, the frame buffer and a VP8L pixel buffer are each at most
/// <c>MaxPixels</c> times 4 bytes, and every other request is smaller.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB, <c>gif-decode</c>'s: Identify builds no bitstream decoder, and the walk reads its
/// chunks and metadata without a request; the measured seeds request nothing before it is done.</item>
/// <item><c>BufferBudget</c>, 256 MiB: the requests are summed over the run, and a frame's working buffers are requested
/// again for each frame. The canvas and the rectangles total at most 64 MiB, and a frame's working buffers at most 2.7
/// times its rectangle (a lossy frame with ALPH: the YUV planes, 1.5 bytes a pixel, the ALPH plane, 1, and its VP8L
/// pixels, 4, beside the rectangle's 4), so a run requests at most about 237 MiB. The bound counts the YUV planes,
/// although <c>Vp8Decoder</c> allocates them with <c>new</c> and neither this budget nor <c>MaxRequest</c> sees them;
/// it holds with them, and HeapCeiling covers them.</item>
/// <item><c>HeapCeiling</c>, 384 MiB: the requests, plus the YUV planes, the chunk payload copies, the macroblock rows
/// and the records and warnings no request covers.</item>
/// </list>
/// Measured in Release on 2026-12-06: <c>fuzz-worst.webp</c>, 16 full-canvas 924x924 lossy frames with alpha (the
/// most frame data the 64 MiB charge admits on 16 frames with alpha), 350 to 430 ms for either selector, 111 MB
/// requested and 133 MB on the heap; a 2048x2048 lossless still took 45 ms, a 2048x2048 quality-100 lossy still
/// 180 ms, an 1872x1872 lossy still with alpha 130 ms and 16 lossless 924x924 frames 200 ms. Under SharpFuzz 2.3.0
/// instrumentation, the libFuzzer driver ran <c>fuzz-worst.webp</c> in 991 ms the first time (start-up included) and
/// in 496 to 508 ms after, at selectors 0 and 31, so the limits stay <c>gif-decode</c>'s.
/// </remarks>
public static class WebPDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before each decode with <c>"frames"</c> and -1, or <c>"frame"</c> and the frame index.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new WebPCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "webp-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/WebP",
                "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
                "src/Darkraise/Imaging/Codecs/CanvasDelivery.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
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
                "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageHeader.cs",
                "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
                "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/Bits/BitOrder.cs",
                "src/Darkraise/IO/Bits/LsbBitReader.cs",
                "src/Darkraise/IO/Compression/BoolDecoder.cs",
                "src/Darkraise/IO/Compression/HuffmanDecodeTable.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/Containers/RiffReader.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebPDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 16_777_216,
                IdentifyBudget: 8_388_608,
                BufferBudget: 268_435_456,
                HeapCeiling: 402_653_184
            ),
            "webp-decode.dict",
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
            frames.ThrowIfCountDiffers(frameCount);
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
    // which the oracle checks itself, and the later ones are checked here. A copy of GifDecodeTarget's: sharing it
    // would put this file in gif-decode's hashed sources and ask for a new gif-decode campaign.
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

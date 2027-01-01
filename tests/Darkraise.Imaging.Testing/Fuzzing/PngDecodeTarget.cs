using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>png-decode</c> target: a selector byte, then the file. <c>selector % 3</c> picks the native format, a
/// BGRA choice or the top-left-quarter region; <c>(selector / 3) % 2</c> turns on the CRC repair; <c>selector / 6</c>
/// even decodes every frame, odd decodes frame <c>(selector / 12) % FrameCount</c> alone. A frame sink's contract
/// violation, or a decode whose frame count, animation or pixel format differs from Identify's, ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
public static class PngDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    internal static readonly string[] Prefixes = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    public static FuzzTarget Target { get; } = TargetFor(static () => new PngCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "png-decode",
            Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Png",
                "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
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
                "src/Darkraise/Imaging/Pixels/PixelConverter.cs",
                "src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
                "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/Imaging/Pixels/SimdOps.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/IO/Crc32.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PngCrcRepair.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            // BufferBudget sums every request, and the frame loop requests a band of up to 32 MiB per delivered frame:
            // the largest PngDecodeTargetTests peak (Frame_peak_inputs_pass_within_budget at MaxFrames 16) plus a tenth,
            // rounded up to a multiple of 256 MiB. MaxFrames 16 keeps the slowest input under 2 s instrumented.
            new FuzzBudgets(
                MaxRequest: 33_554_432,
                IdentifyBudget: 134_217_728,
                BufferBudget: 805_306_368,
                HeapCeiling: 805_306_368
            ),
            "png-decode.dict",
            false,
            (input, context) => Run(input, context, createCodec, null)
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    internal static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Func<IImageCodec> createCodec,
        Action<PngFrameChoice>? observe
    )
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        int mode = selector % 3;
        bool repair = (selector / 3) % 2 == 1;
        bool everyFrame = (selector / 6) % 2 == 0;
        ReadOnlyMemory<byte> file = repair ? PngCrcRepair.Repair(input.Span[1..]) : input[1..];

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
        observe?.Invoke(new PngFrameChoice(mode, repair, frame, frameCount));
        var request = new DecodeRequest
        {
            Limits = limits,
            Region = mode == 2 ? new Primitives.RectI(0, 0, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2)) : null,
            Frame = frame ?? 0,
        };

        ImageInfo decoded;
        if (frame is null)
        {
            var frames = new FrameSinks(sink, chooseBgra: mode == 1);
            try
            {
                decoded = codec.DecodeFrames(source, request, frames, context.CancellationToken);
            }
            finally
            {
                frames.ThrowIfViolated();
            }
        }
        else
        {
            decoded = codec.Decode(source, request, sink, context.CancellationToken);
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
    // which the oracle checks itself, and the later ones are checked here.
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

/// <summary>What one <c>png-decode</c> run chose from its selector byte: <paramref name="Frame"/> is null for every frame.</summary>
internal readonly record struct PngFrameChoice(int Mode, bool Repair, int? Frame, int FrameCount);

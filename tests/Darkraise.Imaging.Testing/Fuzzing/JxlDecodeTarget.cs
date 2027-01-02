using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jxl-decode</c> target: the whole input is the file, a bare codestream or the box container. A run identifies
/// it, reads its JPEG XL description, decodes every displayed frame through <see cref="JpegXlCodec.DecodeFrames"/>,
/// decodes the first frame's extra channels and decodes the preview, each into its own sink. A sink's contract
/// violation, or a call whose result disagrees with Identify's or with the description (size, format, frame count,
/// extra channel count, whether a preview exists), ends the run with an <see cref="InvalidOperationException"/>,
/// outside the expected set.
/// </summary>
/// <remarks>
/// The limits are D17's with four frames: <see cref="DecodeLimits.MaxPixels"/> 1,048,576, <see cref="DecodeLimits.MaxFrames"/> 4 and
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> 64 MiB, the others at their defaults. Each call charges its planes,
/// reference slots, trees, histograms, patches and splines to its own budget against the 64 MiB before allocating
/// them, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the largest request is one float plane of at most <c>MaxPixels</c> samples, padded
/// for a filter's border, or a delivered band.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify and ReadInfo read the headers, frame headers, tables of contents and
/// metadata boxes and decode no group.</item>
/// <item><c>BufferBudget</c>, 4 GiB: requests are summed over the run, which decodes up to 4 frames and the first frame
/// again for its extra channels; a frame's charge stays under the 64 MiB, but its stages request and give back planes
/// band by band, so a 1024x1024 frame with alpha, EPF and noise requests about 140 MB.</item>
/// <item><c>HeapCeiling</c>, 5 GiB: the requests, plus the decoder's own tables and the delivered buffers.</item>
/// </list>
/// Measured in Release on 2026-12-18: <c>fuzz-worst.jxl</c>, four 1024x1024 VarDCT frames with alpha, EPF 3, Gaborish
/// and photon noise (ISO 6400), patches off, distance 0.7, 880,016 bytes, ran in 2.5 s cold and 1.1 s warm and requested
/// 649 MB (656 MB on the heap). Sixteen such frames (D17's first limit) took 14 s cold under instrumentation on a hosted
/// runner, past libFuzzer's 10 s, so the frame limit is 4. One frame alone runs in 0.25 s; lossy modular frames with the
/// weighted predictor, and 8x upsampling, cost less. A 5th frame (cjxl's patch frame counts) is refused by
/// <c>MaxFrames</c> before any group is decoded.
/// </remarks>
public static class JxlDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/JpegXl",
        "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
        "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
        "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
        "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
        "src/Darkraise/Imaging/Codecs/DecodeWarning.cs",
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
        "src/Darkraise/Imaging/Pixels/LaneBlock.cs",
        "src/Darkraise/Imaging/Pixels/SimdOps.cs",
        "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 16_777_216, IdentifyBudget: 8_388_608, BufferBudget: 4_294_967_296, HeapCeiling: 5_368_709_120);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "jxl-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "jxl-decode.dict",
            false,
            Run
        );

    /// <summary>Called before each step with its name: identify, frames, extra and preview.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxPixels = 1_048_576,
            MaxFrames = 4,
            MaxDecompressedBytes = 67_108_864,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new JpegXlCodec();
        if (!codec.Sniff(input.Span))
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(input);

        RunHook?.Invoke("identify");
        ImageInfo info = codec.Identify(source, limits, cancellationToken);
        JpegXlInfo described = codec.ReadInfo(source, limits, cancellationToken);
        context.MarkIdentifyDone();
        if ((described.Width, described.Height) != (info.Width, info.Height))
        {
            throw new InvalidOperationException(
                $"ReadInfo reported {described.Width}x{described.Height} where Identify reported {info.Width}x{info.Height}."
            );
        }

        RunHook?.Invoke("frames");
        int frameCount = Math.Max(1, info.FrameCount ?? 1);
        var frames = new FrameSinks(context.UseSink(chooseBgra: false));
        ImageInfo decoded;
        try
        {
            decoded = codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, frames, cancellationToken);
        }
        finally
        {
            frames.ThrowIfViolated();
        }
        frames.ThrowIfCountDiffers(frameCount);
        Agree("DecodeFrames", info, decoded);
        frames.ThrowIfIncomplete(info);

        RunHook?.Invoke("extra");
        IReadOnlyList<JpegXlExtraChannel> channels = codec.DecodeExtraChannels(
            source,
            new DecodeRequest { Limits = limits },
            cancellationToken
        );
        try
        {
            if (channels.Count != described.ExtraChannels.Count)
            {
                throw new InvalidOperationException(
                    $"DecodeExtraChannels gave {channels.Count} channels where ReadInfo lists {described.ExtraChannels.Count}."
                );
            }
            foreach (JpegXlExtraChannel channel in channels)
            {
                if ((channel.Pixels.Width, channel.Pixels.Height) != (info.Width, info.Height))
                {
                    throw new InvalidOperationException(
                        $"An extra channel is {channel.Pixels.Width}x{channel.Pixels.Height} in a {info.Width}x{info.Height} image."
                    );
                }
            }
        }
        finally
        {
            foreach (JpegXlExtraChannel channel in channels)
                channel.Dispose();
        }

        RunHook?.Invoke("preview");
        var previewSink = new ContractSink(chooseBgra: false);
        bool previewed = codec.DecodePreview(source, previewSink, limits, cancellationToken);
        if (previewSink.Violation is string violation)
            throw new InvalidOperationException($"the preview: {violation}");
        if (previewed != described.PreviewSize is not null)
        {
            throw new InvalidOperationException(
                $"DecodePreview returned {previewed} where ReadInfo gives preview size {described.PreviewSize}."
            );
        }
        if (previewed)
            ThrowIfIncomplete(
                previewSink,
                described.PreviewSize!.Value.Width,
                described.PreviewSize.Value.Height,
                null,
                "the preview"
            );
    }

    // A delivery that returned: Begin seen, the whole image as its size and extent, every row of every plane written.
    internal static void ThrowIfIncomplete(ContractSink sink, int width, int height, PixelFormat? format, string what)
    {
        if (sink.Header is not { } header)
            throw new InvalidOperationException($"{what} returned without a Begin.");
        var whole = new Primitives.RectI(0, 0, width, height);
        if (header.Size != new Primitives.SizeI(width, height) || header.Extent != whole)
        {
            throw new InvalidOperationException(
                $"{what} has the size {header.Size.Width}x{header.Size.Height} and the extent {header.Extent} where "
                    + $"{width}x{height} was due."
            );
        }
        if (format is { } expected && header.Format != expected)
            throw new InvalidOperationException($"{what} has the format {header.Format} where {expected} was due.");
        for (int plane = 0; plane < header.Format.PlaneCount; plane++)
        {
            int rows = header.Format.PlaneSize(plane, width, height).Height;
            if (sink.RowsSeen[plane] != rows)
                throw new InvalidOperationException($"{what} returned after {sink.RowsSeen[plane]} of {rows} rows.");
        }
    }

    private static void Agree(string call, ImageInfo identified, ImageInfo decoded)
    {
        if ((decoded.Width, decoded.Height) != (identified.Width, identified.Height))
        {
            throw new InvalidOperationException(
                $"{call} reported {decoded.Width}x{decoded.Height} where Identify reported {identified.Width}x{identified.Height}."
            );
        }
        if (decoded.FrameCount != identified.FrameCount)
        {
            throw new InvalidOperationException(
                $"{call} reported {decoded.FrameCount} frames where Identify reported {identified.FrameCount}."
            );
        }
        if (decoded.PixelFormat != identified.PixelFormat)
        {
            throw new InvalidOperationException(
                $"{call} reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
        }
    }

    // A ContractSink refuses a second Begin, so each frame gets its own: the first frame begun gets the run's sink, which
    // the oracle checks itself, and the later ones are checked here. A copy of AvifDecodeTarget's: sharing it would put
    // this file in avif-decode's hashed sources and ask for a new avif-decode campaign.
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

        public void ThrowIfIncomplete(ImageInfo info)
        {
            JxlDecodeTarget.ThrowIfIncomplete(first, info.Width, info.Height, info.PixelFormat, "Frame 0");
            foreach (var (index, sink) in _later)
                JxlDecodeTarget.ThrowIfIncomplete(sink, info.Width, info.Height, info.PixelFormat, $"Frame {index}");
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

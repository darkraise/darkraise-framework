using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>ico-decode</c> target: a selector byte, then the file, an icon or a cursor. <c>selector % 3</c> decodes every
/// frame, or the frame <c>(selector / 3) % FrameCount</c> alone, or the middle of that frame: the region a quarter in
/// from its left and top, half its width and half its height. A frame sink's contract violation, a decode whose size,
/// pixel format, frame count or structural warnings differ from Identify's, a frame whose header differs from its
/// entry in <see cref="IconDirectory"/>, or a frame left before its last row ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The structural warnings are the directory walk's, every <c>ico.*</c> code: Identify reports them too. A PNG
/// entry's own warnings are found only by a decode. <see cref="Limits"/> lowers
/// <see cref="DecodeLimits.MaxPixels"/> from <c>png-decode</c>'s 4,194,304 to 262,144: a file holds up to sixteen
/// images, the 64 MiB charge admits 16 million pixels of PNG entries in all, and four entries of 2,048 by 2,048
/// interlaced 16-bit RGBA took 1,336 ms in a Release build. The slowest input the lowered limit admits, sixteen such
/// entries of 512 by 512 (<c>seeds/fuzz-worst.ico</c>), takes 350 ms when every frame is decoded and 20 to 26 ms for
/// one frame or a region.
/// <para>
/// <see cref="Limits"/> also lowers <see cref="DecodeLimits.MaxMetadataBytes"/> from 16 MiB to 1 MiB.
/// <c>PngCodec</c> walks the chunks of each PNG entry it decodes; a walk keeps up to that limit of inflated
/// <c>iCCP</c> and XMP <c>iTXt</c> and requests up to four times as much while its buffer doubles, and neither the
/// pixel limit nor the 64 MiB charge bounds it: at 16 MiB, sixteen entries request more than 768 MiB. An entry whose
/// metadata inflates past 1 MiB is refused here; <c>png-decode</c> fuzzes that code at 16 MiB.
/// </para>
/// <para>
/// The budgets follow what the limits admit, not the seeds. The peak input is sixteen PNG entries of 16,384 by 16
/// interlaced 16-bit RGBA, each with a profile that inflates to 524,289 bytes and an XMP packet that inflates to
/// 520,000 (<c>SimpleDecodeTargetTests.Metadata_peak_inputs_pass_within_budget</c>, measured in a Release build):
/// </para>
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the peak input's largest request is 2 MiB, a band of 262,144 pixels at eight bytes
/// each; a metadata walk's largest is about the 1 MiB it may keep.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify and <see cref="IconDirectory.Read"/> each walk the file once, and a
/// walk requests the directory, at most sixteen entries of 16 bytes, and reads of each image only its header: 2,432
/// bytes for the peak input.</item>
/// <item><c>BufferBudget</c>, 256 MiB: the peak input requests 134.4 MiB when every frame is decoded, 8.4 MiB an
/// entry, and 8.4 MiB for one frame or a region. The same entries without metadata request 72 MiB in all.</item>
/// <item><c>HeapCeiling</c>, 256 MiB: the peak input peaks at 35.7 MiB when every frame is decoded and at 6.0 MiB for
/// one frame or a region.</item>
/// </list>
/// </remarks>
public static class IcoDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>
    /// Called before each decode with <c>"frames"</c> and -1, or <c>"frame"</c> or <c>"region"</c> and the frame index.
    /// </summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = For(static () => new IcoCodec(), static () => new CurCodec());

    /// <summary>The target with <paramref name="createCodec"/> in place of both the icon and the cursor codec.</summary>
    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) => For(createCodec, createCodec);

    private static FuzzTarget For(Func<IImageCodec> createIcon, Func<IImageCodec> createCursor) =>
        new(
            "ico-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Ico",
                "src/Darkraise/Imaging/Codecs/Bmp",
                "src/Darkraise/Imaging/Codecs/Png",
                "src/Darkraise/Imaging/Codecs/AnimationInfo.cs",
                "src/Darkraise/Imaging/Codecs/CanvasDelivery.cs",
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
                "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageHeader.cs",
                "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
                "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
                "src/Darkraise/Imaging/Codecs/SliceSource.cs",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
                "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
                "src/Darkraise/Imaging/Pixels/PixelConverter.cs",
                "src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
                "src/Darkraise/Imaging/Pixels/SimdOps.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/Crc32.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/IcoDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 16_777_216,
                IdentifyBudget: 8_388_608,
                BufferBudget: 268_435_456,
                HeapCeiling: 268_435_456
            ),
            "ico-decode.dict",
            false,
            (input, context) => Run(input, context, createIcon, createCursor),
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codecs are instrumented.
    private static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Func<IImageCodec> createIcon,
        Func<IImageCodec> createCursor
    )
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        ReadOnlyMemory<byte> file = input[1..];

        ContractSink sink = context.UseSink(chooseBgra: false);
        IImageCodec codec = createIcon();
        if (!codec.Sniff(file.Span))
        {
            codec = createCursor();
            if (!codec.Sniff(file.Span))
                return;
        }
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        SizeI[] sizes = FrameSizes(IconDirectory.Read(source, limits, context.CancellationToken), info);
        context.MarkIdentifyDone();

        int frame = (selector / 3) % sizes.Length;
        var whole = new Primitives.RectI(0, 0, sizes[frame].Width, sizes[frame].Height);
        ImageInfo decoded;
        switch (selector % 3)
        {
            case 0:
                RunHook?.Invoke("frames", -1);
                var frames = new FrameSinks(sink);
                try
                {
                    decoded = codec.DecodeFrames(
                        source,
                        new DecodeRequest { Limits = limits },
                        frames,
                        context.CancellationToken
                    );
                }
                finally
                {
                    frames.ThrowIfViolated();
                }
                Agree(info, decoded);
                frames.ThrowIfFramesDiffer(sizes);
                break;
            case 1:
                RunHook?.Invoke("frame", frame);
                decoded = codec.Decode(
                    source,
                    new DecodeRequest { Limits = limits, Frame = frame },
                    sink,
                    context.CancellationToken
                );
                Agree(info, decoded);
                Delivered(sink, frame, sizes[frame], whole);
                break;
            default:
                var region = new Primitives.RectI(
                    whole.Width / 4,
                    whole.Height / 4,
                    Math.Max(1, whole.Width / 2),
                    Math.Max(1, whole.Height / 2)
                );
                RunHook?.Invoke("region", frame);
                decoded = codec.Decode(
                    source,
                    new DecodeRequest
                    {
                        Limits = limits,
                        Frame = frame,
                        Region = region,
                    },
                    sink,
                    context.CancellationToken
                );
                Agree(info, decoded);
                Delivered(sink, frame, sizes[frame], region);
                break;
        }
    }

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 262_144,
            MaxFrames = 16,
            MaxDecompressedBytes = 67_108_864,
            MaxMetadataBytes = 1_048_576,
        };

    // The size of each frame, from the directory entry that decodes it. The directory and Identify walk the file
    // alike, so they list the same frames and the same frame 0.
    private static SizeI[] FrameSizes(IconDirectory directory, ImageInfo identified)
    {
        var sizes = new SizeI[directory.Entries.Count(entry => entry.Frame >= 0)];
        foreach (IconEntry entry in directory.Entries)
        {
            if (entry.Frame >= 0)
                sizes[entry.Frame] = new SizeI(entry.Width, entry.Height);
        }
        if (sizes.Length != identified.FrameCount)
            throw new InvalidOperationException(
                $"IconDirectory lists {sizes.Length} frames where Identify reported {identified.FrameCount}."
            );
        if (sizes[0] != new SizeI(identified.Width, identified.Height))
            throw new InvalidOperationException(
                $"IconDirectory gives frame 0 as {sizes[0].Width}x{sizes[0].Height} where Identify reported "
                    + $"{identified.Width}x{identified.Height}."
            );
        return sizes;
    }

    // Every decode reports what Identify does: frame 0's size, whichever frame it decoded. The structural warnings
    // are the directory walk's, every ico.* code; a decode appends the warnings of the PNG images it decoded.
    private static void Agree(ImageInfo identified, ImageInfo decoded)
    {
        if (decoded.Width != identified.Width || decoded.Height != identified.Height)
            throw new InvalidOperationException(
                $"Decode reported {decoded.Width}x{decoded.Height} where Identify reported {identified.Width}x{identified.Height}."
            );
        if (decoded.PixelFormat != identified.PixelFormat)
            throw new InvalidOperationException(
                $"Decode reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
        if (decoded.FrameCount != identified.FrameCount)
            throw new InvalidOperationException(
                $"Decode reported {decoded.FrameCount} frames where Identify reported {identified.FrameCount}."
            );

        DecodeWarning[] fromIdentify = [.. identified.Warnings.Where(w => w.Code.StartsWith("ico.", StringComparison.Ordinal))];
        DecodeWarning[] fromDecode = [.. decoded.Warnings.Where(w => w.Code.StartsWith("ico.", StringComparison.Ordinal))];
        if (!fromDecode.SequenceEqual(fromIdentify))
            throw new InvalidOperationException(
                $"Decode reported the structural warnings [{string.Join(", ", fromDecode.Select(w => w.Code))}] where Identify "
                    + $"reported [{string.Join(", ", fromIdentify.Select(w => w.Code))}]."
            );
    }

    // What a frame's sink holds after a decode that returned: the frame's own size, the extent asked for, Bgra8 and
    // every row of the extent.
    private static void Delivered(ContractSink sink, int frame, SizeI size, Primitives.RectI extent)
    {
        if (sink.Header is not { } header)
            throw new InvalidOperationException($"Frame {frame}: the decode returned without a Begin.");
        if (header.Size != size || header.Extent != extent)
            throw new InvalidOperationException(
                $"Frame {frame}: the sink's header is {header.Size.Width}x{header.Size.Height} with the extent {header.Extent} "
                    + $"where the directory gives {size.Width}x{size.Height} and the extent asked for is {extent}."
            );
        if (header.Format != PixelFormat.Bgra8)
            throw new InvalidOperationException($"Frame {frame}: the sink's header has format {header.Format}, not Bgra8.");
        if (sink.RowsSeen[0] != extent.Height)
            throw new InvalidOperationException(
                $"Frame {frame}: the decode returned after {sink.RowsSeen[0]} of {extent.Height} rows."
            );
    }

    // A ContractSink refuses a second Begin, so each frame gets its own: the first frame begun gets the run's sink,
    // which the oracle checks itself, and the later ones are checked here. A copy of GifDecodeTarget's: sharing it
    // would put this file in gif-decode's hashed sources and ask for a new gif-decode campaign.
    private sealed class FrameSinks(ContractSink first) : IFrameSink
    {
        private readonly List<ContractSink> _sinks = [];
        private string? _violation;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index != _sinks.Count)
                _violation ??= $"BeginFrame({index}) where frame {_sinks.Count} was due.";
            ContractSink sink = _sinks.Count == 0 ? first : new ContractSink(chooseBgra: false);
            _sinks.Add(sink);
            return sink;
        }

        // Only after a decode that returned: a refused file may stop at any frame.
        public void ThrowIfFramesDiffer(SizeI[] sizes)
        {
            if (_sinks.Count != sizes.Length)
                throw new InvalidOperationException(
                    $"DecodeFrames delivered {_sinks.Count} frames where Identify reported {sizes.Length}."
                );
            for (int frame = 0; frame < sizes.Length; frame++)
                Delivered(
                    _sinks[frame],
                    frame,
                    sizes[frame],
                    new Primitives.RectI(0, 0, sizes[frame].Width, sizes[frame].Height)
                );
        }

        public void ThrowIfViolated()
        {
            if (_violation is not null)
                throw new InvalidOperationException(_violation);
            for (int frame = 1; frame < _sinks.Count; frame++)
            {
                if (_sinks[frame].Violation is string violation)
                    throw new InvalidOperationException($"Frame {frame}: {violation}");
            }
        }
    }
}

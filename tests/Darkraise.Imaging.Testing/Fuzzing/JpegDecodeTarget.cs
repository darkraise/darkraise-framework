using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jpeg-decode</c> target: the whole input is the file, with no selector byte. Each run identifies it, decodes it
/// at full size into the run's sink, then decodes it again at 1/8 scale (<see cref="DecodeRequest.TargetSize"/> of an
/// eighth of each side, rounded up) into a second contract sink.
/// </summary>
/// <remarks>
/// The budgets follow from <see cref="Limits"/> and the 1 MiB input ceiling:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the largest single request is an assembled ICC profile or Photoshop block, at most
/// <see cref="DecodeLimits.MaxMetadataBytes"/> (16 MiB); a lossless sample plane is at most
/// (16,384 + 3) x (256 + 3) samples of 2 bytes, about 8.5 MB; a coefficient-store row at most about 1 MB.</item>
/// <item><c>IdentifyBudget</c>, 64 MiB: kept metadata is at most 16 MiB and each kept byte is requested at most twice
/// (the segment copy, then the assembled block), 32 MiB, plus the header window over the 1 MiB input.</item>
/// <item><c>BufferBudget</c>, 320 MiB: identify, then two decodes, each requesting the input (1 MiB), its metadata twice
/// (32 MiB) and a coefficient store or lossless planes of at most <see cref="DecodeLimits.MaxDecompressedBytes"/>
/// (64 MiB): 64 + 2 x 97 = 258 MiB.</item>
/// <item><c>HeapCeiling</c>, 768 MiB: the requests, plus each decode's output of at most 64 MiB, which reaches the sink
/// without a request, plus the scan tables and row bands no request covers.</item>
/// </list>
/// </remarks>
public static class JpegDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The seed corpus, relative to the verification assets.</summary>
    public const string SeedDirectory = "conformance/jpeg/cases";

    [ThreadStatic]
    private static ContractSink? t_lastScaledSink;

    /// <summary>The sink of the last scaled decode on this thread, or null.</summary>
    internal static ContractSink? LastScaledSink => t_lastScaledSink;

    public static FuzzTarget Target { get; } =
        new(
            "jpeg-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Jpeg",
                "src/Darkraise/Imaging/Codecs/Dct",
                "src/Darkraise/Imaging/Pixels/LaneBlock.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
                "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
                "src/Darkraise/Imaging/Codecs/DecodeWarning.cs",
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Codecs/ExifOrientation.cs",
                "src/Darkraise/Imaging/Codecs/IFormatChoosingSink.cs",
                "src/Darkraise/Imaging/Codecs/IImageCodec.cs",
                "src/Darkraise/Imaging/Codecs/IPixelSink.cs",
                "src/Darkraise/Imaging/Codecs/ImageFormatInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageHeader.cs",
                "src/Darkraise/Imaging/Codecs/ImageInfo.cs",
                "src/Darkraise/Imaging/Codecs/ImageMetadata.cs",
                "src/Darkraise/Imaging/Codecs/MetadataSupport.cs",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
                "src/Darkraise/Imaging/Pixels/JpegColor.cs",
                "src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
                "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/Bits/BitOrder.cs",
                "src/Darkraise/IO/Bits/MsbBitReader.cs",
                "src/Darkraise/IO/Compression/QmDecoder.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JpegDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 16_777_216,
                IdentifyBudget: 67_108_864,
                BufferBudget: 335_544_320,
                HeapCeiling: 805_306_368
            ),
            null,
            false,
            Run
        );

    /// <summary>The limits of every run: 16,384 per axis, 4 MiP, 64 MiB decoded, 100 scans.</summary>
    public static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 1,
            MaxDecompressedBytes = 67_108_864,
            MaxScans = 100,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        t_lastScaledSink = null;
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new JpegCodec();
        if (!codec.Sniff(input.Span))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(input);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();

        codec.Decode(
            source,
            new DecodeRequest { Limits = limits },
            context.UseSink(chooseBgra: false),
            context.CancellationToken
        );

        // The run has one sink, so a contract break of the scaled decode surfaces as an exception the oracle reports.
        var scaled = new ContractSink(chooseBgra: false);
        t_lastScaledSink = scaled;
        var request = new DecodeRequest { Limits = limits, TargetSize = new SizeI((info.Width + 7) / 8, (info.Height + 7) / 8) };
        codec.Decode(source, request, scaled, context.CancellationToken);
        if (scaled.Violation is { } violation)
            throw new InvalidOperationException($"The 1/8 decode broke the sink contract: {violation}");
    }
}

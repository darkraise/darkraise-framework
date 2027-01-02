using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>tiff-decode</c> target: the whole input is the file. A run identifies it, decodes its first
/// <see cref="MaxPages"/> pages through <see cref="TiffCodec.DecodeFrames"/>, each into its own sink, and decodes the
/// top-left quarter of page 0. A sink's contract violation, a call whose description disagrees with Identify's (page
/// 0's size and format, the page count), a page delivered past the first four or one left before its last row ends the
/// run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// <see cref="Limits"/> holds a page to 4,194,304 pixels and 16,384 a side, each call to 64 MiB decompressed (D14's
/// running total over the pages of one call) and 16 MiB read, so strips that share one range cannot read the input
/// more than sixteen times over, and the directory walk and the metadata to 1 MiB: overlapping full directories, which
/// <c>seeds/fuzz-worst.tif</c> holds, stop at the parsed-entry total. So:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 64 MiB: a call's largest request is a JPEG segment's decoded rows or a band of rows, under
/// the call's 64 MiB charge.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify walks the directories and reads page 0's metadata, each under the 1 MiB
/// cap, and decodes nothing.</item>
/// <item><c>BufferBudget</c>, 512 MiB: three calls, each under its 64 MiB charge and its 16 MiB read, with the JPEG
/// decoder's own stores, each checked against the 64 MiB too.</item>
/// <item><c>HeapCeiling</c>, 1 GiB: the requests, plus the decoders' tables and the directories' entries.</item>
/// </list>
/// Measured in Release on 2026-12-22: <c>TiffDecodeTargetTests</c>' peak input, four pages the call's 64 MiB admits (a
/// progressive 4:2:0 JPEG strip of 2048x2048, 16-bit RGB in Deflate strips with the predictor, 16-bit RGBA in LZW tiles
/// and a 4096x1024 Group 4 page), 178,347 bytes, ran in 0.6 to 1.2 s with every step decoded and requested 62 MB, the
/// largest request 12 MiB and the identify phase 1,600 bytes, with 27 to 34 MB on the heap.
/// </remarks>
public static class TiffDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most pages a run decodes.</summary>
    public const int MaxPages = 4;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/Tiff",
        "src/Darkraise/Imaging/Codecs/Jpeg",
        "src/Darkraise/Imaging/Codecs/Dct",
        "src/Darkraise/Imaging/Pixels/LaneBlock.cs",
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
        "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
        "src/Darkraise/Imaging/Pixels/JpegColor.cs",
        "src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs",
        "src/Darkraise/Imaging/Pixels/JpegResample.cs",
        "src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs",
        "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
        "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
        "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
        "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/IO/Bits/BitOrder.cs",
        "src/Darkraise/IO/Bits/MsbBitReader.cs",
        "src/Darkraise/IO/Bits/LsbBitWriter.cs",
        "src/Darkraise/IO/Bits/MsbBitWriter.cs",
        "src/Darkraise/IO/Compression/CcittFaxDecoder.cs",
        "src/Darkraise/IO/Compression/CcittFaxTables.cs",
        "src/Darkraise/IO/Compression/LzwDecoder.cs",
        "src/Darkraise/IO/Compression/LzwEncoder.cs",
        "src/Darkraise/IO/Compression/LzwOptions.cs",
        "src/Darkraise/IO/Compression/QmDecoder.cs",
        "src/Darkraise/IO/Containers/ContainerLimits.cs",
        "src/Darkraise/IO/Containers/TiffIfd.cs",
        "src/Darkraise/IO/Containers/TiffIfdWriter.cs",
        "src/Darkraise/IO/Containers/TiffReader.cs",
        "src/Darkraise/IO/Containers/TiffReader.Values.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 67_108_864, IdentifyBudget: 8_388_608, BufferBudget: 536_870_912, HeapCeiling: 1_073_741_824);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "tiff-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/TiffDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "tiff-decode.dict",
            false,
            Run,
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    /// <summary>Called before each step with its name: identify, pages and region.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxDecompressedBytes = 67_108_864,
            MaxInputBytes = 16_777_216,
            MaxMetadataBytes = 1_048_576,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new TiffCodec();
        if (!codec.Sniff(input.Span))
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(input);

        RunHook?.Invoke("identify");
        ImageInfo info = codec.Identify(source, limits, cancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("pages");
        var pages = new PageSinks(context.UseSink(chooseBgra: false));
        ImageInfo decoded;
        try
        {
            decoded = codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, pages, cancellationToken);
        }
        finally
        {
            pages.ThrowIfViolated();
        }
        Agree("DecodeFrames", info, decoded);
        pages.ThrowIfIncomplete(Math.Min(MaxPages, info.FrameCount ?? 1));

        RunHook?.Invoke("region");
        var quarter = new Primitives.RectI(0, 0, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2));
        var regionSink = new ContractSink(chooseBgra: false);
        ImageInfo region = codec.Decode(
            source,
            new DecodeRequest { Limits = limits, Region = quarter },
            regionSink,
            cancellationToken
        );
        if (regionSink.Violation is string violation)
            throw new InvalidOperationException($"the region: {violation}");
        Agree("The region's decode", info, region);
        if (regionSink.Header is not { } header || header.Extent != quarter || regionSink.RowsSeen[0] != quarter.Height)
        {
            throw new InvalidOperationException(
                $"The region's decode of {quarter} returned with the extent {regionSink.Header?.Extent} after "
                    + $"{(regionSink.Header is null ? 0 : regionSink.RowsSeen[0])} rows."
            );
        }
    }

    // Every call describes page 0, whichever pages it decoded.
    private static void Agree(string call, ImageInfo identified, ImageInfo decoded)
    {
        if ((decoded.Width, decoded.Height) != (identified.Width, identified.Height))
        {
            throw new InvalidOperationException(
                $"{call} reported {decoded.Width}x{decoded.Height} where Identify reported {identified.Width}x{identified.Height}."
            );
        }
        if (decoded.PixelFormat != identified.PixelFormat)
        {
            throw new InvalidOperationException(
                $"{call} reported format {decoded.PixelFormat} where Identify reported {identified.PixelFormat}."
            );
        }
        if (decoded.FrameCount != identified.FrameCount)
        {
            throw new InvalidOperationException(
                $"{call} reported {decoded.FrameCount} pages where Identify reported {identified.FrameCount}."
            );
        }
    }

    // A ContractSink refuses a second Begin, so each page gets its own: the first page gets the run's sink, which the
    // oracle checks itself, and the later ones are checked here; the page after the last one decoded gets null, which
    // ends the decode. A copy of IcoDecodeTarget's: sharing it would put this file in ico-decode's hashed sources.
    private sealed class PageSinks(ContractSink first) : IFrameSink
    {
        private readonly List<ContractSink> _sinks = [];
        private string? _violation;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index != _sinks.Count)
                _violation ??= $"BeginFrame({index}) where page {_sinks.Count} was due.";
            if (_sinks.Count == MaxPages)
                return null;
            ContractSink sink = _sinks.Count == 0 ? first : new ContractSink(chooseBgra: false);
            _sinks.Add(sink);
            return sink;
        }

        // Only after a decode that returned: a refused file may stop at any page.
        public void ThrowIfIncomplete(int expected)
        {
            if (_sinks.Count != expected)
            {
                throw new InvalidOperationException(
                    $"DecodeFrames delivered {_sinks.Count} pages where Identify's count gives {expected}."
                );
            }
            for (int page = 0; page < _sinks.Count; page++)
            {
                ContractSink sink = _sinks[page];
                if (sink.Header is not { } header)
                    throw new InvalidOperationException($"Page {page}: the decode returned without a Begin.");
                if (sink.RowsSeen[0] != header.Extent.Height)
                {
                    throw new InvalidOperationException(
                        $"Page {page}: the decode returned after {sink.RowsSeen[0]} of {header.Extent.Height} rows."
                    );
                }
            }
        }

        public void ThrowIfViolated()
        {
            if (_violation is not null)
                throw new InvalidOperationException(_violation);
            for (int page = 1; page < _sinks.Count; page++)
            {
                if (_sinks[page].Violation is string violation)
                    throw new InvalidOperationException($"Page {page}: {violation}");
            }
        }
    }
}

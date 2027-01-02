using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jbig2-decode</c> target. An input that begins with JBIG2's file signature is a file: a run identifies it,
/// decodes its first <see cref="MaxPages"/> pages through <see cref="Jbig2Codec.DecodeFrames"/>, each into its own sink,
/// and decodes the middle of page 0. Any other input is one image of a PDF: the length of its shared segments in two
/// bytes, highest first, those segments, and its own, which a run opens and decodes. A sink's contract violation, a call
/// whose description disagrees with Identify's (page 0's size and format, the page count), a page delivered past the
/// first four or one left before its last row, and an embedded page of another size than the one announced or with bits
/// past its width end the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// <see cref="Limits"/> holds every bitmap to 4,194,304 pixels and 16,384 a side and each page's work to 67,108,864 units
/// of about a pixel, at least eight for a byte that stays in memory, which data that ended can spend whole on empty height
/// classes and export runs (the conformance cases <c>refuse-symbols-empty-classes</c> and
/// <c>refuse-symbols-empty-export-runs</c>). A run decodes at most five pages. So:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 64 MiB: an array of arithmetic contexts, as long as a symbol identifier's bits make it, is
/// charged its length before it is allocated.</item>
/// <item><c>IdentifyBudget</c>, 1 MiB: the file, which is read whole; opening it requests nothing more.</item>
/// <item><c>BufferBudget</c>, 384 MiB: five pages, each under its 64 Mi units of work, of which a byte requested takes at
/// least one, with the file read three times and a band of rows a page.</item>
/// <item><c>HeapCeiling</c>, 512 MiB: those requests, collected or not, and the objects of the smallest bitmaps.</item>
/// </list>
/// Measured in Release on 2026-12-23: the peak input <c>seeds/fuzz-worst.jb2</c>, 1,029 bytes whose four pages of
/// 2048x2048 each spend 66 million units, most on regions with a moved adaptive pixel, ran in 1.5 to 2.0 s with every
/// step decoded and requested 20 MB, the largest request 512 KiB, with 18 MB on the heap.
/// </remarks>
public static class Jbig2DecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most pages of a file a run decodes.</summary>
    public const int MaxPages = 4;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/Jbig2",
        "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
        "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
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
        "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
        "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/IO/Compression/CcittFaxDecoder.cs",
        "src/Darkraise/IO/Compression/CcittFaxTables.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 67_108_864, IdentifyBudget: 1_048_576, BufferBudget: 402_653_184, HeapCeiling: 536_870_912);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "jbig2-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/Jbig2DecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "jbig2-decode.dict",
            false,
            Run,
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    /// <summary>Called before each step with its name: identify, pages and region, or embedded.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    /// <summary>The input that holds one image of a PDF: its shared segments, which may be empty, and its own.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="globals"/> is longer than two bytes can say.</exception>
    public static byte[] Embedded(ReadOnlySpan<byte> globals, ReadOnlySpan<byte> page)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(globals.Length, ushort.MaxValue, nameof(globals));
        byte[] input = new byte[2 + globals.Length + page.Length];
        BinaryPrimitives.WriteUInt16BigEndian(input, (ushort)globals.Length);
        globals.CopyTo(input.AsSpan(2));
        page.CopyTo(input.AsSpan(2 + globals.Length));
        return input;
    }

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxDecompressedBytes = 67_108_864,
            MaxInputBytes = 1_048_576,
            MaxMetadataBytes = 1_048_576,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new Jbig2Codec();
        if (codec.Sniff(input.Span))
            RunFile(codec, input, context);
        else
            RunEmbedded(input, context);
    }

    private static void RunEmbedded(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        CancellationToken cancellationToken = context.CancellationToken;
        if (input.Length < 2 || BinaryPrimitives.ReadUInt16BigEndian(input.Span) is var length && length > input.Length - 2)
            return;
        RunHook?.Invoke("embedded");
        ReadOnlyMemory<byte> globals = input.Slice(2, length);
        Jbig2Document document = Jbig2Document.OpenEmbedded(globals, input[(2 + length)..], Limits(), cancellationToken);
        context.MarkIdentifyDone();
        Jbig2Bitmap bitmap = document.Decode(0, cancellationToken);

        Jbig2Page page = document.Pages[0];
        if (document.Pages.Count != 1 || (bitmap.Width, bitmap.Height) != (page.Width, page.Height))
        {
            throw new InvalidOperationException(
                $"The page is {bitmap.Width}x{bitmap.Height} where the first of {document.Pages.Count} pages is "
                    + $"{page.Width}x{page.Height}."
            );
        }
        int padding = (bitmap.Stride * 8) - bitmap.Width;
        for (int y = 0; padding > 0 && y < bitmap.Height; y++)
        {
            if ((bitmap.Row(y)[^1] & ((1 << padding) - 1)) != 0)
                throw new InvalidOperationException($"Row {y} has bits past its width of {bitmap.Width}.");
        }
    }

    private static void RunFile(Jbig2Codec codec, ReadOnlyMemory<byte> input, FuzzContext context)
    {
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
        var middle = new Primitives.RectI(
            info.Width / 3,
            info.Height / 3,
            Math.Max(1, info.Width / 3),
            Math.Max(1, info.Height / 3)
        );
        var regionSink = new ContractSink(chooseBgra: false);
        ImageInfo region = codec.Decode(
            source,
            new DecodeRequest { Limits = limits, Region = middle },
            regionSink,
            cancellationToken
        );
        if (regionSink.Violation is string violation)
            throw new InvalidOperationException($"the region: {violation}");
        Agree("The region's decode", info, region);
        if (regionSink.Header is not { } header || header.Extent != middle || regionSink.RowsSeen[0] != middle.Height)
        {
            throw new InvalidOperationException(
                $"The region's decode of {middle} returned with the extent {regionSink.Header?.Extent} after "
                    + $"{(regionSink.Header is null ? 0 : regionSink.RowsSeen[0])} rows."
            );
        }
    }

    // Every call describes page 0, whichever pages it decoded.
    private static void Agree(string call, ImageInfo identified, ImageInfo decoded)
    {
        if (
            (decoded.Width, decoded.Height, decoded.PixelFormat, decoded.FrameCount)
            != (identified.Width, identified.Height, identified.PixelFormat, identified.FrameCount)
        )
        {
            throw new InvalidOperationException(
                $"{call} reported {decoded.Width}x{decoded.Height} {decoded.PixelFormat} of {decoded.FrameCount} pages where "
                    + $"Identify reported {identified.Width}x{identified.Height} {identified.PixelFormat} of {identified.FrameCount}."
            );
        }
    }

    // A ContractSink refuses a second Begin, so each page gets its own: the first page gets the run's sink, which the
    // oracle checks itself, and the later ones are checked here; the page after the last one decoded gets null, which
    // ends the decode. A copy of TiffDecodeTarget's: sharing it would put this file in tiff-decode's hashed sources.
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

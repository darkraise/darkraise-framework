using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>raw-dng</c> target: the whole input is the file; one that <see cref="RawSniffer"/> does not call a DNG returns at
/// once. A run reads the camera's colours and the picture's size, draws a preview through
/// <see cref="RawDecoder.DecodePreview"/>, and decodes the picture. A picture of another size than the reader stated, one
/// left before its last row, one with other colours than the reader gave, or a preview that breaks the sink's contract ends
/// the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The picture is decoded on one thread, so that the oracle's meters, which count the target's own thread, see all of it and
/// one input always takes the same path; the same code runs on several. <see cref="Limits"/> holds a picture to 1,048,576
/// pixels and 8,192 a side, everything held at a time to 32 MiB, and what one decode reads to 4 MiB, so that strips sharing
/// one range cannot read the input more than four times over. So:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 32 MiB: any one buffer lies under the limit of what is held at a time.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: the colours and the size read directories, tags and opcode lists, which
/// <c>MaxMetadataBytes</c> holds to 1 MiB, and decode nothing.</item>
/// <item><c>BufferBudget</c>, 512 MiB: a warp copies its picture, and of the corrections a list may hold, 16 pixels a pixel of
/// the largest picture, sixteen can be warps; the segments' own decoders rent for each segment.</item>
/// <item><c>HeapCeiling</c>, 1 GiB: the requests and the decoders' tables, made anew for each segment.</item>
/// </list>
/// Measured in Release on 2026-12-23: the worst seed, <c>seeds/fuzz-worst.dng</c>, an X-Trans mosaic of 1024x1024 with as
/// many corrections as its lists may hold, 133,967 bytes, ran in 1.3 s and requested 49 MB, the largest request 18 MB, with
/// 34 MB on the heap.
/// </remarks>
public static class RawDngTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the decoder.</summary>
    public const int MaxFileBytes = 1_048_576;

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 33_554_432, IdentifyBudget: 8_388_608, BufferBudget: 536_870_912, HeapCeiling: 1_073_741_824);

    // Declared after Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "raw-dng",
            ["Darkraise.Imaging.Formats.Raw", .. PngDecodeTarget.Prefixes],
            [
                "src/Darkraise/Imaging/Formats/Raw",
                // The decoders of the lossy segments, of the predictors and of the previews.
                .. JxlDecodeTarget.SourceFiles,
                "src/Darkraise/Imaging/Codecs/Jpeg",
                "src/Darkraise/Imaging/Codecs/Dct",
                "src/Darkraise/Imaging/Codecs/ExifOrientation.cs",
                "src/Darkraise/Imaging/Codecs/Tiff/TiffPredictor.cs",
                "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
                "src/Darkraise/Imaging/Pixels/JpegColor.cs",
                "src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs",
                "src/Darkraise/IO/Compression/QmDecoder.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/Containers/TiffIfd.cs",
                "src/Darkraise/IO/Containers/TiffReader.cs",
                "src/Darkraise/IO/Containers/TiffReader.Values.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/RawDngTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "raw-dng.dict",
            false,
            Run,
            static error =>
                error is RawDecodeException or MalformedFileException or UnsupportedFormatException or ImageLimitExceededException
        );

    /// <summary>Called before each step with its name: facts, preview and picture.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 8_192,
            MaxHeight = 8_192,
            MaxPixels = 1_048_576,
            MaxDecompressedBytes = 33_554_432,
            MaxInputBytes = 4_194_304,
            MaxMetadataBytes = 1_048_576,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the decoder are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        if (RawSniffer.IdentifyRaw(source) != RawFileKind.Dng)
            return;

        IRawFormatReader reader = RawFormats.Resolve(source);
        var decoder = new RawDecoder();
        DecodeLimits limits = Limits();
        var decode = new RawDecodeContext(limits, 1, context.CancellationToken);

        RunHook?.Invoke("facts");
        RawCameraColor stated = decoder.ReadCameraColor(source, limits, context.CancellationToken);
        SizeI size = reader.ReadSize(source, decode);
        context.MarkIdentifyDone();

        // Most files have none, and a picture whose previews are damaged is still decoded.
        RunHook?.Invoke("preview");
        var preview = new ContractSink(chooseBgra: false);
        bool drawn = false;
        try
        {
            drawn = decoder.DecodePreview(source, limits, new SizeI(256, 256), preview, context.CancellationToken);
        }
        catch (FileFormatException) { }
        if (preview.Violation is string violation)
            throw new InvalidOperationException($"the preview: {violation}");
        if (drawn)
            Complete("The preview", preview);

        RunHook?.Invoke("picture");
        ContractSink sink = context.UseSink(chooseBgra: false);
        RawCameraColor color = RawPipeline.Run(reader, source, sink, decode);
        Complete("The picture", sink);
        if (sink.Header!.Size != size)
            throw new InvalidOperationException($"The picture is {sink.Header.Size} where its reader stated {size}.");
        if (!SameNumbers(stated.CamMul, color.CamMul) || !SameNumbers(stated.RgbCam, color.RgbCam))
            throw new InvalidOperationException("The picture has other colours than its reader stated.");
    }

    private static void Complete(string what, ContractSink sink)
    {
        if (sink.Header is not { } header || sink.RowsSeen[0] != header.Extent.Height)
        {
            throw new InvalidOperationException(
                $"{what} returned after {(sink.Header is null ? 0 : sink.RowsSeen[0])} of {sink.Header?.Extent.Height} rows."
            );
        }
    }

    // Not a number equals itself here.
    private static bool SameNumbers(float[] first, float[] second) => first.AsSpan().SequenceEqual(second);
}

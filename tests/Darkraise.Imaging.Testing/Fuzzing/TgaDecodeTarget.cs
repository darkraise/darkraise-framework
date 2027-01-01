using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>tga-decode</c> target: the whole input is the file, with no selector byte. A TGA has no signature, so the
/// file is taken when <see cref="IImageCodec.SniffWithHint"/> takes its header with the extension <c>.tga</c>. Each
/// run identifies it and decodes it into the run's sink. A decode whose size, pixel format, frame count or structural
/// warning differs from Identify's, a sink header that differs from them, or a decode that returns before its last
/// row ends the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The structural warning is <c>tga.truncated</c> of an uncompressed file, which the header and the file's length
/// decide: Identify reports it too. A run-length file's warnings are found only by a decode. The decoder refuses an
/// image of more than <see cref="DecodeLimits.MaxPixels"/> (4,194,304) and charges the delivered bytes against
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> (64 MiB) before it decodes, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: a band is at most 256 rows of 16,384 pixels at 4 bytes each, as stored and as
/// delivered.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify reads the 18-byte header and requests nothing.</item>
/// <item><c>BufferBudget</c>, 64 MiB: a band of stored rows and a band of delivered rows, 32 MiB measured, and for a
/// run-length file a 64 KiB input window in place of the stored band.</item>
/// <item><c>HeapCeiling</c>, 128 MiB: the requests, plus the 256-entry colour map and the warnings no request
/// covers.</item>
/// </list>
/// The slowest input found, a 2,048 by 2,048 bottom-up 32-bit run-length file of one-pixel runs
/// (<c>seeds/fuzz-worst.tga</c>), takes 31 ms in a Release build.
/// </remarks>
public static class TgaDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before the decode with <c>"decode"</c> and 0.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new TgaCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "tga-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Tga",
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
                "tests/Darkraise.Imaging.Testing/Fuzzing/TgaDecodeTarget.cs",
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
            "tga-decode.dict",
            false,
            (input, context) => Run(input, context, createCodec),
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> file, FuzzContext context, Func<IImageCodec> createCodec)
    {
        if (file.IsEmpty || file.Length > MaxFileBytes)
            return;

        ContractSink sink = context.UseSink(chooseBgra: false);
        IImageCodec codec = createCodec();
        if (!codec.SniffWithHint(file.Span, ".tga"))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("decode", 0);
        ImageInfo decoded = codec.Decode(source, new DecodeRequest { Limits = limits }, sink, context.CancellationToken);

        TgaHeader header = TgaHeader.Parse(file.Span[..Math.Min(file.Length, TgaHeader.Bytes)], file.Length, limits);
        Agree(info, decoded, !header.RunLength, sink);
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

    // A copy of the comparison each simple target keeps: sharing it would put one file in five targets' hashed
    // sources and ask for five campaigns when it changes.
    private static void Agree(ImageInfo identified, ImageInfo decoded, bool truncationIsStructural, ContractSink sink)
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

        DecodeWarning[] fromIdentify = [.. identified.Warnings.Where(w => w.Code.StartsWith("tga.", StringComparison.Ordinal))];
        DecodeWarning[] fromDecode = [.. decoded.Warnings.Where(w => truncationIsStructural && w.Code == "tga.truncated")];
        if (!fromDecode.SequenceEqual(fromIdentify))
            throw new InvalidOperationException(
                $"Decode reported the structural warnings [{string.Join(", ", fromDecode.Select(w => w.Code))}] where Identify "
                    + $"reported [{string.Join(", ", fromIdentify.Select(w => w.Code))}]."
            );

        if (sink.Header is not { } header)
            throw new InvalidOperationException("Decode returned without a Begin.");
        var whole = new Primitives.RectI(0, 0, identified.Width, identified.Height);
        if (header.Size != new SizeI(identified.Width, identified.Height) || header.Extent != whole)
            throw new InvalidOperationException(
                $"The sink's header is {header.Size.Width}x{header.Size.Height} with the extent {header.Extent} where Identify "
                    + $"reported {identified.Width}x{identified.Height}."
            );
        if (header.Format != identified.PixelFormat)
            throw new InvalidOperationException(
                $"The sink's header has format {header.Format} where Identify reported {identified.PixelFormat}."
            );
        for (int plane = 0; plane < header.Format.PlaneCount; plane++)
        {
            int rows = header.Format.PlaneSize(plane, header.Extent.Width, header.Extent.Height).Height;
            if (sink.RowsSeen[plane] != rows)
                throw new InvalidOperationException($"Decode returned after {sink.RowsSeen[plane]} of {rows} rows.");
        }
    }
}

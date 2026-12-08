using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>pnm-decode</c> target: the whole input is the file, with no selector byte. Each run identifies it
/// and decodes it into the run's sink. A decode whose size, pixel format, frame count or structural warning differs
/// from Identify's, a sink header that differs from them, or a decode that returns before its last row ends the run
/// with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The structural warning is <c>pnm.truncated</c> of a raw PNM or a PFM, which the header and the file's length
/// decide: Identify reports it too. A plain file's warnings are found only by a decode. The decoder refuses an image
/// of more than <see cref="DecodeLimits.MaxPixels"/> (4,194,304) and charges the delivered bytes against
/// <see cref="DecodeLimits.MaxDecompressedBytes"/> (64 MiB) before it decodes, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 48 MiB: a band of a colour PFM is at most 256 rows of 16,384 pixels at 12 bytes each;
/// every other format's band is smaller.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: the header is read from 512 bytes on the stack, then from one request of at
/// most 65,536 bytes.</item>
/// <item><c>BufferBudget</c>, 128 MiB: a band of stored rows and a band of delivered rows, 96 MiB measured for the
/// colour PFM above, and three header reads (Identify's, the decode's and the comparison's).</item>
/// <item><c>HeapCeiling</c>, 128 MiB: the requests, plus the warnings no request covers.</item>
/// </list>
/// The slowest input found, a raw 2,048 by 2,048 <c>P4</c> bitmap (<c>seeds/fuzz-worst.ppm</c>), takes 13 ms in a
/// Release build.
/// </remarks>
public static class PnmDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>Called before the decode with <c>"decode"</c> and 0.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new PnmCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "pnm-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Pnm",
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
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PnmDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 50_331_648,
                IdentifyBudget: 8_388_608,
                BufferBudget: 134_217_728,
                HeapCeiling: 134_217_728
            ),
            "pnm-decode.dict",
            false,
            (input, context) => Run(input, context, createCodec),
            static error => error is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> file, FuzzContext context, Func<IImageCodec> createCodec)
    {
        if (file.IsEmpty || file.Length > MaxFileBytes)
            return;

        ContractSink sink = context.UseSink(chooseBgra: false);
        IImageCodec codec = createCodec();
        if (!codec.Sniff(file.Span))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("decode", 0);
        ImageInfo decoded = codec.Decode(source, new DecodeRequest { Limits = limits }, sink, context.CancellationToken);

        PnmHeader header = PnmHeader.Read(source, limits, context.CancellationToken);
        Agree(info, decoded, !header.IsPlain, sink);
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

        DecodeWarning[] fromIdentify = [.. identified.Warnings.Where(w => w.Code.StartsWith("pnm.", StringComparison.Ordinal))];
        DecodeWarning[] fromDecode = [.. decoded.Warnings.Where(w => truncationIsStructural && w.Code == "pnm.truncated")];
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

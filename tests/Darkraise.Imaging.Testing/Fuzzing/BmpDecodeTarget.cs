using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>bmp-decode</c> target: the whole input is the file, with no selector byte. Each run identifies it and decodes
/// it into the run's sink. A decode whose size, pixel format, frame count or structural warning differs from
/// Identify's, a sink header that differs from them, or a decode that returns before its last row ends the run with
/// an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The structural warning is <c>bmp.truncated</c> of an uncompressed file, which the header and the file's length
/// decide: Identify reports it too. A run-length file's warnings and a PNG or JPEG payload's are found only by a
/// decode. A PNG or JPEG payload is identified once by Identify and once more by the decode, then decoded once.
/// <para>
/// <see cref="Limits"/> lowers <see cref="DecodeLimits.MaxMetadataBytes"/> from 16 MiB to 1 MiB. Each of
/// <c>PngCodec</c>'s chunk walks, one per Identify and one per decode of a PNG payload, keeps up to that limit of
/// inflated <c>iCCP</c> and XMP <c>iTXt</c> and requests up to four times as much while its buffer doubles, whatever
/// the pixel limit. A BMP's own profile and a JPEG payload's metadata are stored bytes of an input of at most 1 MiB,
/// so the lower limit refuses only a PNG payload whose metadata inflates past 1 MiB; <c>png-decode</c> fuzzes that
/// code at 16 MiB.
/// </para>
/// <para>
/// The budgets follow what the limits admit, not the seeds. The peak inputs are a PNG payload of 16,384 by 256
/// interlaced 16-bit RGBA with a profile that inflates to 524,289 bytes and an XMP packet that inflates to 520,000,
/// and a progressive JPEG payload of 2,048 by 2,048
/// (<c>SimpleDecodeTargetTests.Metadata_peak_inputs_pass_within_budget</c>, measured in a Release build):
/// </para>
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 32 MiB: the PNG payload's band, 256 rows of 16,384 pixels at eight bytes each. A band of
/// the BMP's own rows is at most 256 rows of 16,384 pixels at four bytes, 16 MiB, and the JPEG payload's largest
/// request is 128 KiB.</item>
/// <item><c>IdentifyBudget</c>, 16 MiB: Identify of the PNG payload requests 4.0 MiB, its chunk walk; of the JPEG
/// payload, 2,132 bytes. The BMP's own header read is 2,048 bytes.</item>
/// <item><c>BufferBudget</c>, 256 MiB: the PNG payload requests 76.5 MiB in all and the JPEG payload 28.0 MiB.</item>
/// <item><c>HeapCeiling</c>, 256 MiB: the PNG payload peaks at 69.1 MiB and the JPEG payload at 12.3 MiB.</item>
/// </list>
/// The slowest input found, a PNG payload of 2,048 by 2,048 interlaced 16-bit RGBA (<c>seeds/fuzz-worst.bmp</c>), takes
/// 286 ms in a Release build; the slowest of the BMP's own encodings, run-length runs over 2,048 by 2,048, takes 33 ms,
/// and a progressive JPEG payload 100 ms.
/// </remarks>
public static class BmpDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    // BmpCodec reads this much of the file for its header.
    private const int HeadBytes = 2048;

    /// <summary>Called before the decode with <c>"decode"</c> and 0.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } = TargetFor(static () => new BmpCodec());

    internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec) =>
        new(
            "bmp-decode",
            PngDecodeTarget.Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Bmp",
                "src/Darkraise/Imaging/Codecs/Png",
                "src/Darkraise/Imaging/Codecs/Jpeg",
                "src/Darkraise/Imaging/Codecs/Dct",
                "src/Darkraise/Imaging/Pixels/LaneBlock.cs",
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
                "src/Darkraise/Imaging/Pixels/JpegColor.cs",
                "src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.cs",
                "src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs",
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
                "src/Darkraise/IO/Bits/BitOrder.cs",
                "src/Darkraise/IO/Bits/MsbBitReader.cs",
                "src/Darkraise/IO/Compression/QmDecoder.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/BmpDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 33_554_432,
                IdentifyBudget: 16_777_216,
                BufferBudget: 268_435_456,
                HeapCeiling: 268_435_456
            ),
            "bmp-decode.dict",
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
        if (!codec.Sniff(file.Span))
            return;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("decode", 0);
        ImageInfo decoded = codec.Decode(source, new DecodeRequest { Limits = limits }, sink, context.CancellationToken);

        BmpHeader header = BmpHeaderReader.Parse(file.Span[..Math.Min(file.Length, HeadBytes)], file.Length, limits);
        Agree(info, decoded, header.Encoding == BmpEncoding.Uncompressed, sink);
    }

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 16,
            MaxDecompressedBytes = 67_108_864,
            MaxMetadataBytes = 1_048_576,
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

        DecodeWarning[] fromIdentify = [.. identified.Warnings.Where(w => w.Code.StartsWith("bmp.", StringComparison.Ordinal))];
        DecodeWarning[] fromDecode = [.. decoded.Warnings.Where(w => truncationIsStructural && w.Code == "bmp.truncated")];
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

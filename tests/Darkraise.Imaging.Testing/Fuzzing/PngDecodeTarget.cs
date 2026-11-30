using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>png-decode</c> target: a selector byte, then the file. <c>selector % 3</c> picks the native format, a
/// BGRA choice or the top-left-quarter region; <c>(selector / 3) % 2</c> turns on the CRC repair.
/// </summary>
public static class PngDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    internal static readonly string[] Prefixes = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    public static FuzzTarget Target { get; } =
        new(
            "png-decode",
            Prefixes,
            [
                "src/Darkraise/Imaging/Codecs/Png",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
                "src/Darkraise/Imaging/Codecs/EncodeFrame.cs",
                "src/Darkraise/Imaging/Codecs/EncoderOptions.cs",
                "src/Darkraise/Imaging/Codecs/IFormatChoosingSink.cs",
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
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PngCrcRepair.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 33_554_432,
                IdentifyBudget: 134_217_728,
                BufferBudget: 335_544_320,
                HeapCeiling: 805_306_368
            ),
            "png-decode.dict",
            false,
            Run
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        int mode = selector % 3;
        bool repair = (selector / 3) % 2 == 1;
        ReadOnlyMemory<byte> file = repair ? PngCrcRepair.Repair(input.Span[1..]) : input[1..];

        ContractSink sink = context.UseSink(chooseBgra: mode == 1);
        var codec = new PngCodec();
        if (!codec.Sniff(file.Span))
            return;
        var limits = new DecodeLimits
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 1,
            MaxDecompressedBytes = 67_108_864,
        };
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codec.Identify(source, limits, context.CancellationToken);
        context.MarkIdentifyDone();
        var request = new DecodeRequest
        {
            Limits = limits,
            Region = mode == 2 ? new Primitives.RectI(0, 0, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2)) : null,
        };
        codec.Decode(source, request, sink, context.CancellationToken);
    }
}

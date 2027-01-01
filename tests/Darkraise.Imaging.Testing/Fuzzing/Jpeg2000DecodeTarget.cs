using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

// The testing namespace has a RectI of its own, which would win over a directive above the namespace.
using RectI = Darkraise.Imaging.Primitives.RectI;

/// <summary>
/// The <c>jpeg2000-decode</c> target: the whole input is a JP2 file or a bare codestream. A run identifies it, decodes
/// it, decodes it for a target of a quarter of each side, decodes a region of its middle and decodes its components halved
/// once with the palette left alone, as a caller with colours of its own does. A sink's contract violation, a decode left
/// before its last row, a call whose description disagrees with Identify's, or components that are not the area they claim
/// ends the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// <see cref="Limits"/> holds a picture to 1,048,576 pixels and 16,384 a side and what a decode holds to 32 MiB; from the
/// pixels follow the codec's own caps, 65,536 resolutions of tile components and 33,554,432 samples of all components. So:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 32 MiB: every array the input sizes is charged against what a decode holds.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify reads headers and boxes, whose kept parts are under the 1 MiB metadata
/// cap, and an index entry for each tile-part of the input.</item>
/// <item><c>BufferBudget</c>, 1 GiB: four decodes, each of at most 128 MiB of samples a row of tiles at a time, as
/// coefficients and as planes.</item>
/// <item><c>HeapCeiling</c>, 512 MiB: what one decode holds, the requests let go since the last collection and the
/// records of blocks and precincts.</item>
/// </list>
/// Measured in Release on 2026-12-24: <c>Jpeg2000DecodeTargetTests</c>' peak input, a 1024x1024 8-bit RGB picture at a
/// ratio of 3.5, 898,757 bytes, ran in 0.3 to 0.4 s with every step decoded and requested 40 MB, the largest request 4 MiB
/// and the identify phase 45 bytes, with 35 MB on the heap.
/// </remarks>
public static class Jpeg2000DecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/Jpeg2000",
        "src/Darkraise/Imaging/Codecs/Tiff/TiffLab.cs",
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
        "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/IO/Containers/ContainerLimits.cs",
        "src/Darkraise/IO/Containers/IsoBmffReader.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 33_554_432, IdentifyBudget: 8_388_608, BufferBudget: 1_073_741_824, HeapCeiling: 536_870_912);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "jpeg2000-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/Jpeg2000DecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "jpeg2000-decode.dict",
            false,
            Run,
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    /// <summary>Called before each step with its name: identify, decode, scaled, region and components.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 1_048_576,
            MaxDecompressedBytes = 33_554_432,
            MaxInputBytes = 16_777_216,
            MaxMetadataBytes = 1_048_576,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new Jpeg2000Codec();
        if (!codec.Sniff(input.Span))
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(input);

        RunHook?.Invoke("identify");
        ImageInfo info = codec.Identify(source, limits, cancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("decode");
        Decode(null, context.UseSink(chooseBgra: false));

        RunHook?.Invoke("scaled");
        DecodeScaled(new SizeI((info.Width + 3) / 4, (info.Height + 3) / 4));

        RunHook?.Invoke("region");
        var middle = new RectI(info.Width / 4, info.Height / 4, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2));
        Decode(middle, new ContractSink(chooseBgra: false));

        RunHook?.Invoke("components");
        DecodedPicture picture = Jpeg2000Decoder.DecodeComponents(
            source,
            new ComponentRequest(Reduction: 1),
            applyPalette: false,
            limits,
            cancellationToken
        );
        foreach (DecodedComponent component in picture.Components)
        {
            if (component.Samples.Length != (long)component.Width * component.Height)
            {
                throw new InvalidOperationException(
                    $"A component of {component.Width}x{component.Height} came with {component.Samples.Length} samples."
                );
            }
        }

        void DecodeScaled(SizeI target)
        {
            var sink = new ContractSink(chooseBgra: false);
            codec.Decode(source, new DecodeRequest { Limits = limits, TargetSize = target }, sink, cancellationToken);
            if (sink.Violation is string violation)
                throw new InvalidOperationException(violation);
            if (
                sink.Header is not { Extent: var extent }
                || extent.Width < target.Width
                || extent.Height < target.Height
                || extent.Width > info.Width
                || extent.Height > info.Height
                || sink.RowsSeen[0] != extent.Height
            )
            {
                throw new InvalidOperationException(
                    $"The decode of {info.Width}x{info.Height} for {target.Width}x{target.Height} returned "
                        + $"{sink.Header?.Extent.Width}x{sink.Header?.Extent.Height} after {(sink.Header is null ? 0 : sink.RowsSeen[0])} rows."
                );
            }
        }

        void Decode(RectI? region, ContractSink sink)
        {
            ImageInfo decoded = codec.Decode(
                source,
                new DecodeRequest { Limits = limits, Region = region },
                sink,
                cancellationToken
            );
            if (sink.Violation is string violation)
                throw new InvalidOperationException(violation);
            if (
                (decoded.Width, decoded.Height, decoded.PixelFormat, decoded.Orientation)
                != (info.Width, info.Height, info.PixelFormat, info.Orientation)
            )
            {
                throw new InvalidOperationException(
                    $"The decode reported {decoded.Width}x{decoded.Height} {decoded.PixelFormat} where Identify reported "
                        + $"{info.Width}x{info.Height} {info.PixelFormat}."
                );
            }
            RectI expected = region ?? new RectI(0, 0, info.Width, info.Height);
            if (sink.Header is not { } header || header.Extent != expected || sink.RowsSeen[0] != expected.Height)
            {
                throw new InvalidOperationException(
                    $"The decode of {expected} returned with the extent {sink.Header?.Extent} after "
                        + $"{(sink.Header is null ? 0 : sink.RowsSeen[0])} rows."
                );
            }
        }
    }
}

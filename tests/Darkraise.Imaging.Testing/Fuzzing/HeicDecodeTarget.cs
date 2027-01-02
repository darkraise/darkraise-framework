using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>heic-decode</c> target: the whole input is the file. A run identifies it, decodes it, decodes its top-left
/// quarter, lists its auxiliary images and decodes the first four of them, each decode into its own sink. A sink's
/// contract violation, or a call whose result disagrees with Identify's or with the listing (size, format, bit depth),
/// ends the run with an <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// The limits are D15's: <see cref="DecodeLimits.MaxPixels"/> 1,048,576, <see cref="DecodeLimits.MaxWidth"/> and
/// <see cref="DecodeLimits.MaxHeight"/> 4,096 and <see cref="DecodeLimits.MaxDecompressedBytes"/> 64 MiB, the others
/// at their defaults. Each call charges its HEVC pictures, coding maps, cropped planes and canvases to its own budget
/// against the 64 MiB before allocating them, so:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 16 MiB: the largest request is a composed canvas of at most <c>MaxPixels</c> pixels of
/// 8 bytes, or one cropped plane.</item>
/// <item><c>IdentifyBudget</c>, 8 MiB: Identify reads the boxes and the slice headers and decodes no picture.</item>
/// <item><c>BufferBudget</c>, 768 MiB: requests summed over the run's seven decodes, each admitted up to 64 MiB.</item>
/// <item><c>HeapCeiling</c>, 1 GiB: the requests, plus the decoder's own picture arrays and the container's
/// records.</item>
/// </list>
/// Measured in Release on 2026-12-18: <c>fuzz-worst.heic</c>, a 1024x1024 10-bit 4:2:0 image with four 1024x1024
/// 10-bit 4:0:0 auxiliary images (alpha, depth, a gain map and an unknown URN), HM noise at QP 36 and 42, 930,049
/// bytes, ran in 1.3 s with every step decoded and requested 66 MB (67 MB on the heap), the largest request 2 MiB.
/// </remarks>
public static class HeicDecodeTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the codec.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The most auxiliary images a run decodes.</summary>
    public const int MaxAuxiliaryDecodes = 4;

    internal static IReadOnlyList<string> SourceFiles { get; } =
    [
        "src/Darkraise/Imaging/Codecs/Heic",
        "src/Darkraise/Imaging/Codecs/Heif",
        "src/Darkraise/Imaging/Codecs/CicpColour.cs",
        "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
        "src/Darkraise/Imaging/Codecs/CodecCapabilities.cs",
        "src/Darkraise/Imaging/Codecs/CodecCheckpoints.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs",
        "src/Darkraise/Imaging/Codecs/DecodeRequest.cs",
        "src/Darkraise/Imaging/Codecs/DecodeWarning.cs",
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
        "src/Darkraise/Imaging/Pixels/PixelBuffer.cs",
        "src/Darkraise/Imaging/Pixels/PixelConverter.cs",
        "src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs",
        "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
        "src/Darkraise/Imaging/Pixels/SampleDepth.cs",
        "src/Darkraise/Imaging/Pixels/SimdOps.cs",
        "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        "src/Darkraise/Imaging/Pixels/YCbCrMatrix.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/IO/Containers/ContainerCheckpoints.cs",
        "src/Darkraise/IO/Containers/ContainerLimits.cs",
        "src/Darkraise/IO/Containers/HeifItem.cs",
        "src/Darkraise/IO/Containers/HeifMeta.cs",
        "src/Darkraise/IO/Containers/IsoBmffReader.cs",
        "src/Darkraise/IO/Containers/IsoTrack.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 16_777_216, IdentifyBudget: 8_388_608, BufferBudget: 805_306_368, HeapCeiling: 1_073_741_824);

    // Declared after SourceFiles and Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "heic-decode",
            PngDecodeTarget.Prefixes,
            [
                .. SourceFiles,
                "tests/Darkraise.Imaging.Testing/Fuzzing/HeicDecodeTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "heic-decode.dict",
            false,
            Run
        );

    /// <summary>Called before each step with its name: identify, decode, region, list, and aux-0 to aux-3.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxPixels = 1_048_576,
            MaxWidth = 4_096,
            MaxHeight = 4_096,
            MaxDecompressedBytes = 67_108_864,
        };

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and DecodeLimits and the codec are instrumented.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        var codec = new HeicCodec();
        if (!codec.Sniff(input.Span))
            return;
        CancellationToken cancellationToken = context.CancellationToken;
        DecodeLimits limits = Limits();
        using IByteSource source = ByteSource.FromMemory(input);

        RunHook?.Invoke("identify");
        ImageInfo info = codec.Identify(source, limits, cancellationToken);
        context.MarkIdentifyDone();

        RunHook?.Invoke("decode");
        ContractSink sink = context.UseSink(chooseBgra: false);
        Agree("Decode", info, codec.Decode(source, new DecodeRequest { Limits = limits }, sink, cancellationToken));

        RunHook?.Invoke("region");
        var quarter = new Primitives.RectI(0, 0, Math.Max(1, info.Width / 2), Math.Max(1, info.Height / 2));
        var regionSink = new ContractSink(chooseBgra: false);
        ImageInfo region = codec.Decode(
            source,
            new DecodeRequest { Limits = limits, Region = quarter },
            regionSink,
            cancellationToken
        );
        ThrowIfViolated("the region", regionSink);
        Agree("The region's decode", info, region);
        if (regionSink.Header is { } header && (header.Extent.Width, header.Extent.Height) != (quarter.Width, quarter.Height))
        {
            throw new InvalidOperationException(
                $"The region's decode delivered {header.Extent.Width}x{header.Extent.Height} for a {quarter.Width}x{quarter.Height} region."
            );
        }

        RunHook?.Invoke("list");
        IReadOnlyList<HeicAuxiliaryImage> auxiliaries = codec.GetAuxiliaryImages(source, limits, cancellationToken);
        for (int index = 0; index < Math.Min(MaxAuxiliaryDecodes, auxiliaries.Count); index++)
        {
            RunHook?.Invoke($"aux-{index}");
            HeicAuxiliaryImage listed = auxiliaries[index];
            if (listed.Index != index)
                throw new InvalidOperationException($"Auxiliary image {index} is listed with index {listed.Index}.");
            var auxiliarySink = new ContractSink(chooseBgra: false);
            ImageInfo decoded = codec.DecodeAuxiliary(
                source,
                index,
                new DecodeRequest { Limits = limits },
                auxiliarySink,
                cancellationToken
            );
            ThrowIfViolated($"auxiliary image {index}", auxiliarySink);
            AgreeAuxiliary(listed, decoded);
        }
    }

    private static void ThrowIfViolated(string what, ContractSink sink)
    {
        if (sink.Violation is string violation)
            throw new InvalidOperationException($"{what}: {violation}");
    }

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
    }

    private static void AgreeAuxiliary(HeicAuxiliaryImage listed, ImageInfo decoded)
    {
        (int width, int height) = listed.CleanAperture is { } clap ? (clap.Width, clap.Height) : (listed.Width, listed.Height);
        if ((decoded.Width, decoded.Height) != (width, height))
        {
            throw new InvalidOperationException(
                $"Auxiliary image {listed.Index} decoded to {decoded.Width}x{decoded.Height} where its listing gives {width}x{height}."
            );
        }
        if (decoded.BitsPerSample != listed.BitDepth)
        {
            throw new InvalidOperationException(
                $"Auxiliary image {listed.Index} decoded at {decoded.BitsPerSample} bits where its listing gives {listed.BitDepth}."
            );
        }
    }
}

using Darkraise.Imaging.Metadata;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>metadata-read</c> target: the whole input is a file of any container. It sniffs it, reads every block in
/// lenient and in strict mode, and builds the properties, the thumbnails' listing and the blocks.
/// </summary>
public static class MetadataReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    // The module reads no CodecBuffers: MaxRequest, IdentifyBudget and BufferBudget are MetadataLimits.MaxTotalBytes
    // (64 MiB), and HeapCeiling four times it (256 MiB) for the models a read builds beside the blocks it loads.
    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 67_108_864, IdentifyBudget: 67_108_864, BufferBudget: 67_108_864, HeapCeiling: 268_435_456);

    internal static IReadOnlyList<string> Prefixes { get; } =
    ["Darkraise.Imaging.Metadata", "Darkraise.Imaging.Codecs.JpegXl", "Darkraise.IO"];

    // Declared after Budgets and Prefixes: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new("metadata-read", Prefixes, Sources("MetadataReadTarget.cs"), Budgets, "metadata-read.dict", false, Run);

    // Imaging/Metadata and the shared files it reaches: the JPEG XL readers it shares with the codec, and files the
    // metadata epic left unchanged.
    internal static IReadOnlyList<string> Sources(string target) =>
        [
            "src/Darkraise/Imaging/Metadata",
            "src/Darkraise/Imaging/Codecs/JpegXl/Bitstream",
            "src/Darkraise/Imaging/Codecs/JpegXl/Container",
            "src/Darkraise/Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlBitWriter.cs",
            "src/Darkraise/IO/Containers",
            "src/Darkraise/IO/AllocationHook.cs",
            "src/Darkraise/IO/ByteSource.cs",
            "src/Darkraise/IO/IByteSource.cs",
            "src/Darkraise/Imaging/Codecs/SliceSource.cs",
            "src/Darkraise/Imaging/FileFormatException.cs",
            "src/Darkraise/IO/LimitExceededException.cs",
            "src/Darkraise/Imaging/ImagingException.cs",
            $"tests/Darkraise.Imaging.Testing/Fuzzing/{target}",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
        ];

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        MetadataSet set = MetadataReader.Read(source, new MetadataReadOptions(), context.CancellationToken);
        _ = set.Properties;
        _ = set.Thumbnails.Count;
        _ = set.ToBlocks();
        MetadataReader.Read(source, new MetadataReadOptions { Strict = true }, context.CancellationToken);
    }
}

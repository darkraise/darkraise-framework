using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>tiff-ifd</c> target: the whole input is a TIFF, BigTIFF or DCP file. It walks the IFD chain and every sub-IFD
/// pointer, validates every IFD's value ranges and reads every entry with the typed read its type takes.
/// </summary>
public static class TiffIfdTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    private static readonly ushort[] PointerTags = [330, 34665, 34853, 40965];

    // Budgets follow from the limits: MaxRequest is MaxValueBytes (8 MiB, a 1 MiB BYTE value widened to 64 bits);
    // there is no identify phase, so IdentifyBudget and BufferBudget are both MaxTotalBytes (64 MiB); HeapCeiling is
    // four times MaxTotalBytes (256 MiB) for the entry objects and lists the reader builds beside its arrays.
    public static FuzzTarget Target { get; } =
        new(
            "tiff-ifd",
            ["Darkraise.IO"],
            [
                "src/Darkraise/IO/Containers/TiffReader.cs",
                "src/Darkraise/IO/Containers/TiffReader.Values.cs",
                "src/Darkraise/IO/Containers/TiffIfd.cs",
                "src/Darkraise/IO/Containers/TiffIfdWriter.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/TiffIfdTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 8_388_608,
                IdentifyBudget: 67_108_864,
                BufferBudget: 67_108_864,
                HeapCeiling: 268_435_456
            ),
            "tiff-ifd.dict",
            false,
            Run
        );

    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once
    // the fuzzer's trace map exists, and ContainerLimits is instrumented.
    internal static ContainerLimits Limits =>
        new(MaxNestingDepth: 16, MaxChainLength: 256, MaxValueBytes: 8_388_608, MaxTotalBytes: 67_108_864, MaxEntries: 4_096);

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        var rules = new TiffHeaderRules(true, true, true, true, [0x4352]);
        TiffReader reader = TiffReader.Open(source, 0, Limits, rules, context.CancellationToken);
        var pending = new Queue<TiffIfd>(reader.ReadChain());
        while (pending.TryDequeue(out TiffIfd? ifd))
        {
            ifd.ValidateValueRanges();
            foreach (TiffEntry entry in ifd.Entries)
            {
                Read(reader, entry);
                if (Array.IndexOf(PointerTags, entry.Tag) >= 0 || entry.Type is 13 or 18)
                {
                    foreach (TiffIfd sub in reader.ReadSubIfds(entry))
                        pending.Enqueue(sub);
                }
            }
        }
    }

    private static void Read(TiffReader reader, TiffEntry entry)
    {
        switch (entry.Type)
        {
            case 2:
                reader.ReadAscii(entry);
                break;
            case 5 or 10:
                reader.ReadRationals(entry);
                break;
            case 11 or 12:
                reader.ReadDoubles(entry);
                break;
            case 6 or 8 or 9 or 17:
                reader.ReadInt64s(entry);
                break;
            case 1 or 3 or 4 or 13 or 16 or 18:
                reader.ReadUInt64s(entry);
                break;
            default:
                if (entry.HasKnownType)
                    reader.ReadBytes(entry);
                break;
        }
    }
}

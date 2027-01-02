using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>isobmff</c> target: the whole input is an ISOBMFF file. It walks the box tree through the container boxes
/// to the depth cap, reads a HEIF item model from every <c>meta</c> box (every item's data, and every grid) and the
/// sample tables of every <c>trak</c> box.
/// </summary>
public static class IsoBmffTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The samples enumerated per track; the run-length tables can declare 2^32 - 1 in a few hundred bytes.</summary>
    public const int EnumeratedSamples = 4_096;

    /// <summary>The evenly spaced indices looked up per track, besides its last sample.</summary>
    public const int SpacedLookups = 16;

    private static readonly string[] Containers =
    [
        "moov",
        "trak",
        "edts",
        "mdia",
        "minf",
        "dinf",
        "stbl",
        "mvex",
        "moof",
        "traf",
        "mfra",
        "udta",
        "iprp",
        "ipco",
        "grpl",
        "meco",
    ];

    // Budgets follow from the limits: MaxRequest is MaxValueBytes (8 MiB, a 1 MiB BYTE value widened to 64 bits);
    // there is no identify phase, so IdentifyBudget and BufferBudget are both MaxTotalBytes (64 MiB); HeapCeiling is
    // four times MaxTotalBytes (256 MiB) for the box lists, items and properties the readers build beside their arrays.
    public static FuzzTarget Target { get; } =
        new(
            "isobmff",
            ["Darkraise.IO"],
            [
                "src/Darkraise/IO/Containers/IsoBmffReader.cs",
                "src/Darkraise/IO/Containers/HeifMeta.cs",
                "src/Darkraise/IO/Containers/HeifItem.cs",
                "src/Darkraise/IO/Containers/IsoTrack.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/IsoBmffTarget.cs",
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
            "isobmff.dict",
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
        IsoBmffReader reader = IsoBmffReader.Open(source, Limits, context.CancellationToken);
        Visit(reader, reader.TopLevel());
    }

    private static void Visit(IsoBmffReader reader, IReadOnlyList<IsoBox> boxes)
    {
        foreach (IsoBox box in boxes)
        {
            string type = box.TypeName;
            if (type == "meta")
            {
                ReadMeta(reader, box);
                Visit(reader, reader.Children(box, skipPayloadBytes: 4));
                continue;
            }

            if (type == "trak")
                ReadTrack(reader, box);
            if (Array.IndexOf(Containers, type) >= 0)
                Visit(reader, reader.Children(box));
        }
    }

    private static void ReadMeta(IsoBmffReader reader, IsoBox meta)
    {
        HeifMeta heif = HeifMeta.Read(reader, meta);
        heif.Find(heif.PrimaryItemId);
        foreach (HeifItem item in heif.Items)
        {
            if (item.Type == "grid")
                heif.ReadGrid(item);
            else
                heif.ReadItemData(item);
        }
    }

    private static void ReadTrack(IsoBmffReader reader, IsoBox trak)
    {
        IsoTrack track = IsoTrack.Read(reader, trak);
        int enumerated = 0;
        foreach (IsoSample _ in track.Samples())
        {
            if (++enumerated == EnumeratedSamples)
                break;
        }

        long last = track.SampleCount - 1;
        if (last < 0)
            return;
        track.Sample(last);
        for (int k = 0; k < SpacedLookups; k++)
            track.Sample(last * k / SpacedLookups);
    }
}

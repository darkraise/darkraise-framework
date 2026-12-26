using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The makers' raw files, one target for each family of compressions. The input is a file, or a kept file: the letters
/// <c>KEPT</c>, the length of a camera's file, the number of its ranges in 16 bits, the offset and length of each, all
/// little-endian, and the ranges' bytes; every other byte of the camera's file is zero. The cuts of conformance/raw-vendor-*
/// take this form as seeds (tools/fuzz/raw_vendor_seeds.py), so that a change always falls on a byte that is read.
/// </summary>
/// <remarks>
/// A run reads the colours and the size from the headers, looks for previews, reads the frame on one thread, and makes it
/// linear; a frame of at most 1,048,576 samples goes through the whole pipeline instead. Drawing previews and the demosaicing
/// of larger pictures are raw-dng's work.
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 64 MiB: any one buffer lies under the limit of what is held at a time.</item>
/// <item><c>IdentifyBudget</c>, 16 MiB: directories, maker notes and tables of codes, read up to four times.</item>
/// <item><c>BufferBudget</c>, 512 MiB and <c>HeapCeiling</c>, 1 GiB: several stages of a picture under that limit.</item>
/// </list>
/// Measured in Release on 2026-12-26 over all 95 cuts: the slowest, fujifilm-x-t50, ran in 0.35 s; the most was
/// fujifilm-finepix-s2pro's, 39 MB requested with a largest request of 26 MB and 39 MB on the heap.
/// </remarks>
public static class RawVendorTargets
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the decoder.</summary>
    public const int MaxFileBytes = 1_048_576;

    private const int MostPipelineSamples = 1_048_576;
    private const string Folder = "src/Darkraise/Imaging/Formats/Raw/";

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 67_108_864, IdentifyBudget: 16_777_216, BufferBudget: 536_870_912, HeapCeiling: 1_073_741_824);

    // Declared after Budgets: static properties initialize in text order.
    /// <summary>The targets, by the order of the makers in the README.</summary>
    public static IReadOnlyList<FuzzTarget> All { get; } =
    [
        Target("raw-canon", [RawFileKind.CanonCr2, RawFileKind.CanonCrw], "Canon"),
        Target("raw-crx", [RawFileKind.CanonCr3], "Canon", "LibRaw"),
        Target("raw-nikon-sony", [RawFileKind.NikonNef, RawFileKind.SonyArw], "Nikon", "Sony", "LibRaw"),
        Target("raw-fujifilm", [RawFileKind.FujifilmRaf], "Fujifilm", "LibRaw"),
        Target(
            "raw-compact",
            [RawFileKind.PanasonicRw2, RawFileKind.OlympusOrf, RawFileKind.PentaxPef, RawFileKind.SamsungSrw],
            "Panasonic",
            "Olympus",
            "Pentax",
            "Samsung",
            "LibRaw"
        ),
        Target("raw-medium", [RawFileKind.PhaseOneIiq, RawFileKind.HasselbladFff], "MediumFormat", "LibRaw"),
        Target("raw-vc5", [RawFileKind.Dng], "GoPro", "Dng"),
        Target(
            "raw-legacy",
            [RawFileKind.KodakRaw, RawFileKind.LeafMos, RawFileKind.MinoltaMrw, RawFileKind.EpsonErf],
            "Legacy",
            "MediumFormat/RgbPreviews.cs"
        ),
        Target("raw-x3f", [RawFileKind.SigmaX3f], "Sigma"),
    ];

    /// <summary>Called before each step with its name: facts, previews and picture.</summary>
    [ThreadStatic]
    internal static Action<string>? RunHook;

    internal static DecodeLimits Limits() =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 8_388_608,
            MaxDecompressedBytes = 67_108_864,
            MaxInputBytes = 268_435_456,
            MaxMetadataBytes = 4_194_304,
        };

    /// <summary>The form of an input that keeps some ranges of a file.</summary>
    internal static byte[] Pack(long length, IReadOnlyList<(int Offset, int Length)> ranges, ReadOnlySpan<byte> kept)
    {
        const int Head = 10;
        byte[] input = new byte[Head + ranges.Count * 8 + kept.Length];
        "KEPT"u8.CopyTo(input);
        BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(4), checked((uint)length));
        BinaryPrimitives.WriteUInt16LittleEndian(input.AsSpan(8), checked((ushort)ranges.Count));
        for (int i = 0; i < ranges.Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(Head + i * 8), ranges[i].Offset);
            BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(Head + i * 8 + 4), ranges[i].Length);
        }

        kept.CopyTo(input.AsSpan(Head + ranges.Count * 8));
        return input;
    }

    private static FuzzTarget Target(string id, RawFileKind[] kinds, params string[] folders) =>
        new(
            id,
            ["Darkraise.Imaging.Formats.Raw", "Darkraise.IO"],
            [
                Folder + "Cameras",
                Folder + "Compression",
                Folder + "Correction",
                Folder + "Demosaic",
                .. folders.Select(folder => Folder + folder),
                Folder + "CameraColorBuilder.cs",
                Folder + "IRawFormatReader.cs",
                Folder + "RawCorrection.cs",
                Folder + "RawDecodeContext.cs",
                Folder + "RawFormats.cs",
                Folder + "RawFrame.cs",
                Folder + "RawFrameFacts.cs",
                Folder + "RawLevels.cs",
                Folder + "RawMosaic.cs",
                Folder + "RawPicture.cs",
                Folder + "RawPipeline.cs",
                Folder + "RawPreview.cs",
                Folder + "RawRows.cs",
                Folder + "RawSniffer.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                .. id == "raw-crx" ? (string[])["src/Darkraise/Imaging/Codecs/Jpeg2000/WaveletKernels.cs"] : [],
                "src/Darkraise/IO/Containers",
                "tests/Darkraise.Imaging.Testing/Fuzzing/RawVendorTargets.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            null,
            false,
            (input, context) => Run(input, context, kinds),
            static error => error is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context, RawFileKind[] kinds)
    {
        if (input.IsEmpty || input.Length > MaxFileBytes)
            return;
        using IByteSource source = Open(input);
        if (!kinds.Contains(RawSniffer.IdentifyRaw(source)))
            return;

        IRawFormatReader reader = RawFormats.Resolve(source);
        var decode = new RawDecodeContext(Limits(), 1, context.CancellationToken);

        RunHook?.Invoke("facts");
        RawCameraColor stated = reader.ReadColor(source, decode);
        SizeI size = reader.ReadSize(source, decode);
        RunHook?.Invoke("previews");
        foreach (RawPreview preview in reader.ReadPreviews(source, decode))
        {
            if (preview.Offset < 0 || preview.Length <= 0 || preview.Length > source.Length - preview.Offset)
                throw new InvalidOperationException(
                    $"A preview of {preview.Length} bytes at {preview.Offset} is not in the file."
                );
        }

        context.MarkIdentifyDone();
        RunHook?.Invoke("picture");
        using (RawFrame frame = reader.ReadFrame(source, decode))
        {
            Check(frame, size, stated);
            if ((long)frame.Width * frame.Height * frame.Channels > MostPipelineSamples)
            {
                RawLinearizer.Linearize(frame, decode).Dispose();
                return;
            }
        }

        ContractSink sink = context.UseSink(chooseBgra: false);
        RawPipeline.Run(reader, source, sink, decode);
        if (sink.Header is not { } header || sink.RowsSeen[0] != header.Extent.Height)
            throw new InvalidOperationException("The picture returned before its last row.");
    }

    private static void Check(RawFrame frame, SizeI size, RawCameraColor stated)
    {
        RawFrameFacts facts = frame.Facts;
        Primitives.RectI area = facts.ActiveArea;
        if (area.IsEmpty || Primitives.RectI.Intersect(area, new Primitives.RectI(0, 0, frame.Width, frame.Height)) != area)
            throw new InvalidOperationException($"The active area {area} is not in the {frame.Width}x{frame.Height} samples.");
        if ((facts.Crop.Width, facts.Crop.Height) != (size.Width, size.Height))
            throw new InvalidOperationException($"The crop is {facts.Crop} where the headers gave {size}.");
        double white = facts.Levels.White.Min();
        if (!facts.Levels.White.All(double.IsFinite) || !facts.Levels.Black.All(double.IsFinite) || white <= 0)
            throw new InvalidOperationException("The levels are no numbers.");
        if (!SameNumbers(stated.CamMul, facts.Color.CamMul) || !SameNumbers(stated.RgbCam, facts.Color.RgbCam))
            throw new InvalidOperationException("The frame has other colours than its headers stated.");
    }

    // Not a number equals itself here.
    private static bool SameNumbers(float[] first, float[] second) => first.AsSpan().SequenceEqual(second);

    private static IByteSource Open(ReadOnlyMemory<byte> input)
    {
        const int Head = 10;
        ReadOnlySpan<byte> bytes = input.Span;
        if (bytes.Length < Head || !bytes.StartsWith("KEPT"u8))
            return ByteSource.FromMemory(input);

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        int count = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]), (bytes.Length - Head) / 8);
        var ranges = new (long Offset, int Place, int Length)[count];
        int place = Head + count * 8;
        for (int i = 0; i < count; i++)
        {
            uint kept = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(Head + i * 8 + 4)..]);
            int held = (int)Math.Min(kept, (uint)(bytes.Length - place));
            ranges[i] = (BinaryPrimitives.ReadUInt32LittleEndian(bytes[(Head + i * 8)..]), place, held);
            place += held;
        }

        return new KeptSource(input, ranges, length);
    }

    private sealed class KeptSource(ReadOnlyMemory<byte> input, (long Offset, int Place, int Length)[] ranges, long length)
        : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int count = (int)Math.Clamp(length - offset, 0, destination.Length);
            destination = destination[..count];
            destination.Clear();
            foreach ((long start, int place, int size) in ranges)
            {
                long from = Math.Max(offset, start);
                long to = Math.Min(offset + count, start + size);
                if (from < to)
                    input.Span.Slice(place + (int)(from - start), (int)(to - from)).CopyTo(destination[(int)(from - offset)..]);
            }

            return count;
        }

        public void Dispose() { }
    }
}

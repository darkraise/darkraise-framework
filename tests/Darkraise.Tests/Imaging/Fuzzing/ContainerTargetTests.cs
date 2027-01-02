using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class ContainerTargetTests
{
    private static readonly FuzzBudgets ContainerBudgets = new(8_388_608, 67_108_864, 67_108_864, 268_435_456);

    private static readonly string[] SharedSources =
    [
        "src/Darkraise/IO/Containers/ContainerLimits.cs",
        "src/Darkraise/IO/AllocationHook.cs",
        "src/Darkraise/IO/ByteSource.cs",
        "src/Darkraise/IO/IByteSource.cs",
        "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
        "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
        "src/Darkraise/Imaging/FileFormatException.cs",
        "src/Darkraise/IO/LimitExceededException.cs",
        "src/Darkraise/Imaging/ImagingException.cs",
    ];

    [Fact]
    public void Tiff_ifd_target_is_registered()
    {
        FuzzTarget? target = FuzzTargets.Find("tiff-ifd");
        Assert.NotNull(target);
        Assert.Equal(new[] { "Darkraise.IO" }, target.InstrumentPrefixes);
        Assert.Equal(ContainerBudgets, target.Budgets);
        Assert.Equal("tiff-ifd.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        foreach (
            string path in new[]
            {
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
            }
        )
        {
            Assert.Contains(path, target.SourcePaths);
        }
    }

    private const string FuzzingFolder = "tests/Darkraise.Imaging.Testing/Fuzzing";

    [Fact]
    public void Every_target_names_its_own_file_and_not_the_fuzzing_directory()
    {
        foreach (FuzzTarget target in FuzzTargets.All.Where(t => !t.SelfTest))
        {
            Type type = target.Run.Method.DeclaringType!;
            while (type.DeclaringType is not null)
                type = type.DeclaringType;
            string own = $"{FuzzingFolder}/{type.Name}.cs";
            Assert.True(
                target.SourcePaths.Any(p => p == own || own.StartsWith(p + "/", StringComparison.Ordinal)),
                $"{target.Id} does not hash {own}"
            );
            Assert.DoesNotContain(FuzzingFolder, target.SourcePaths);
            Assert.DoesNotContain(target.SourcePaths, p => FuzzingFolder.StartsWith(p + "/", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("png-decode", "PngDecodeTarget.cs", "PngCrcRepair.cs")]
    [InlineData("jpeg-decode", "JpegDecodeTarget.cs")]
    [InlineData("gif-decode", "GifDecodeTarget.cs")]
    [InlineData("dds-decode", "DdsDecodeTarget.cs")]
    [InlineData("wav-decode", "AudioDecodeTarget.cs")]
    [InlineData("vorbis-decode", "AudioDecodeTarget.cs")]
    [InlineData("webp-decode", "WebPDecodeTarget.cs")]
    [InlineData("bmp-decode", "BmpDecodeTarget.cs")]
    [InlineData("ico-decode", "IcoDecodeTarget.cs")]
    [InlineData("tga-decode", "TgaDecodeTarget.cs")]
    [InlineData("pnm-decode", "PnmDecodeTarget.cs")]
    [InlineData("qoi-decode", "QoiDecodeTarget.cs")]
    [InlineData("tiff-ifd", "TiffIfdTarget.cs")]
    [InlineData("riff", "RiffTarget.cs")]
    [InlineData("isobmff", "IsoBmffTarget.cs")]
    public void Each_target_hashes_exactly_its_harness_files(string id, params string[] ownFiles)
    {
        FuzzTarget target = FuzzTargets.Find(id)!;
        string[] expected =
        [
            .. ownFiles
                .Concat(["ContractSink.cs", "FuzzTarget.cs", "FuzzOracle.cs", "FuzzVerdict.cs"])
                .Select(file => $"{FuzzingFolder}/{file}")
                .Order(StringComparer.Ordinal),
        ];
        string[] actual =
        [
            .. target
                .SourcePaths.Where(p => p.StartsWith(FuzzingFolder + "/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(65_535)]
    [InlineData(4_096)]
    public void Tiff_ifd_peak_input_passes_within_budget(int entries)
    {
        FuzzTarget target = FuzzTargets.Find("tiff-ifd")!;
        byte[] file = OverlappingIfds(entries);
        Assert.True(file.Length < 1 << 20, $"{file.Length} bytes");
        AssertPassWithinBudget(target, file, $"{entries} entries");

        IReadOnlyList<(string Name, byte[] Bytes)> seeds = ContainerSeeds.For("tiff-ifd");
        Assert.NotEmpty(seeds);
        foreach ((string name, byte[] bytes) in seeds)
            AssertPassWithinBudget(target, bytes, name);
    }

    [Fact]
    public void Riff_and_isobmff_targets_are_registered()
    {
        (string Id, string[] Readers)[] targets =
        [
            ("riff", ["src/Darkraise/IO/Containers/RiffReader.cs"]),
            (
                "isobmff",
                [
                    "src/Darkraise/IO/Containers/IsoBmffReader.cs",
                    "src/Darkraise/IO/Containers/HeifMeta.cs",
                    "src/Darkraise/IO/Containers/HeifItem.cs",
                    "src/Darkraise/IO/Containers/IsoTrack.cs",
                ]
            ),
        ];
        foreach ((string id, string[] readers) in targets)
        {
            FuzzTarget? target = FuzzTargets.Find(id);
            Assert.True(target is not null, $"no target '{id}'");
            Assert.Equal(new[] { "Darkraise.IO" }, target.InstrumentPrefixes);
            Assert.Equal(ContainerBudgets, target.Budgets);
            Assert.Equal($"{id}.dict", target.Dictionary);
            Assert.False(target.SelfTest);
            Assert.DoesNotContain("src/Darkraise/IO/Containers", target.SourcePaths);
            foreach (string path in readers.Concat(SharedSources))
                Assert.Contains(path, target.SourcePaths);
        }
    }

    [Theory]
    [InlineData("riff-chunks", 0)]
    [InlineData("isobmff-alias", 8)]
    [InlineData("isobmff-alias", 65_535)]
    [InlineData("isobmff-track", 0)]
    public void Riff_and_isobmff_peak_inputs_pass_within_budget(string peak, int extents)
    {
        (string id, byte[] file) = peak switch
        {
            "riff-chunks" => ("riff", EmptyChunks()),
            "isobmff-alias" => ("isobmff", AliasingItem(extents)),
            _ => ("isobmff", HugeTrack()),
        };
        FuzzTarget? target = FuzzTargets.Find(id);
        Assert.True(target is not null, $"no target '{id}'");
        Assert.True(file.Length <= 1 << 20, $"{file.Length} bytes");
        AssertPassWithinBudget(target, file, peak);

        IReadOnlyList<(string Name, byte[] Bytes)> seeds = ContainerSeeds.For(id);
        Assert.NotEmpty(seeds);
        foreach ((string name, byte[] bytes) in seeds)
        {
            FuzzVerdict verdict = AssertPassWithinBudget(target, bytes, name);
            Assert.True(verdict.ExceptionType is null, $"{name}: {verdict.ExceptionType} {verdict.Message}");
        }
    }

    private static FuzzVerdict AssertPassWithinBudget(FuzzTarget target, byte[] input, string label)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{label}: {verdict.Kind} {verdict.Message}");
        FuzzBudgets budgets = target.Budgets;
        Assert.True(verdict.MaxRequestBytes <= budgets.MaxRequest, $"{label}: request {verdict.MaxRequestBytes}");
        Assert.True(verdict.IdentifyBytes <= budgets.IdentifyBudget, $"{label}: identify {verdict.IdentifyBytes}");
        Assert.True(verdict.BufferBytes <= budgets.BufferBudget, $"{label}: buffer {verdict.BufferBytes}");
        Assert.True(verdict.HeapBytes <= budgets.HeapCeiling, $"{label}: heap {verdict.HeapBytes}");
        return verdict;
    }

    // A19's file: classic little-endian IFDs at a 4-byte stride, each declaring the same entry count and chained to
    // the next, as many as fit under 1 MiB.
    private static byte[] OverlappingIfds(int entries)
    {
        int tableEnd = 2 + (12 * entries);
        int ifds = (((1 << 20) - 1 - 8 - tableEnd - 4) / 4) + 1;
        var file = new byte[8 + (4 * (ifds - 1)) + tableEnd + 4];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        for (int k = 0; k < ifds; k++)
        {
            int offset = 8 + (4 * k);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(offset), (ushort)entries);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset + tableEnd), k + 1 < ifds ? (uint)(offset + 4) : 0);
        }
        return file;
    }

    // A 1 MiB RIFF file of empty 8-byte chunks, 32 times the MaxEntries cap.
    private static byte[] EmptyChunks()
    {
        int chunks = ((1 << 20) - 12) / 8;
        var file = new byte[12 + (8 * chunks)];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        for (int k = 0; k < chunks; k++)
            "JUNK"u8.CopyTo(file.AsSpan(12 + (8 * k)));
        return file;
    }

    // A 1 MiB HEIF file whose one item has the given number of extents, each running from offset 0 to the file's end.
    private static byte[] AliasingItem(int extents)
    {
        byte[] hdlr = FullBox("hdlr", 0, U32(0), Ascii("pict"), U32(0), U32(0), U32(0), [0]);
        byte[] pitm = FullBox("pitm", 0, U16(1));
        byte[] iinf = FullBox("iinf", 0, U16(1), FullBox("infe", 2, U16(1), U16(0), Ascii("hvc1"), [0]));
        byte[] iloc = FullBox("iloc", 0, [0x44, 0x00], U16(1), U16(1), U16(0), U16(extents), new byte[8 * extents]);
        byte[] meta = FullBox("meta", 0, hdlr, pitm, iinf, iloc);
        byte[] free = Box("free", new byte[(1 << 20) - meta.Length - 8]);
        return [.. meta, .. free];
    }

    // A22's track: run-length tables declaring 2^32 - 1 two-byte samples in two chunks, inside a moov box.
    private static byte[] HugeTrack()
    {
        const uint N = uint.MaxValue;
        byte[] tkhd = FullBox("tkhd", 0, U32(1), U32(2), U32(7), U32(0), U32(5));
        byte[] mdhd = FullBox("mdhd", 0, U32(1), U32(2), U32(90_000), U32(123_456), U32(0));
        byte[] hdlr = FullBox("hdlr", 0, U32(0), Ascii("vide"), U32(0), U32(0), U32(0), [0]);
        byte[] stbl = Box(
            "stbl",
            FullBox("stsd", 0, U32(0)),
            FullBox("stts", 0, U32(1), U32(N), U32(1)),
            FullBox("stsc", 0, U32(1), U32(1), U32(1u << 31), U32(1)),
            FullBox("stsz", 0, U32(2), U32(N)),
            FullBox("stco", 0, U32(2), U32(100), U32(200))
        );
        return Box("moov", Box("trak", tkhd, Box("mdia", mdhd, hdlr, Box("minf", stbl))));
    }

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = [.. parts.SelectMany(p => p)];
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] FullBox(string type, int version, params byte[][] parts) =>
        Box(
            type,
            [
                [(byte)version, 0, 0, 0],
                .. parts,
            ]
        );

    private static byte[] U16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    private static byte[] U32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}

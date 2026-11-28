using System.Buffers.Binary;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class ContainerTargetTests
{
    private static readonly FuzzBudgets ContainerBudgets = new(8_388_608, 67_108_864, 67_108_864, 268_435_456);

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
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing",
            }
        )
        {
            Assert.Contains(path, target.SourcePaths);
        }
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
    public void Capture_tiff_ifd_seeds() =>
        Assert.Fail(
            string.Join("\n", ContainerSeeds.For("tiff-ifd").Select(s => $"capture {s.Name} {Convert.ToBase64String(s.Bytes)}"))
        );

    private static void AssertPassWithinBudget(FuzzTarget target, byte[] input, string label)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{label}: {verdict.Kind} {verdict.Message}");
        FuzzBudgets budgets = target.Budgets;
        Assert.True(verdict.MaxRequestBytes <= budgets.MaxRequest, $"{label}: request {verdict.MaxRequestBytes}");
        Assert.True(verdict.IdentifyBytes <= budgets.IdentifyBudget, $"{label}: identify {verdict.IdentifyBytes}");
        Assert.True(verdict.BufferBytes <= budgets.BufferBudget, $"{label}: buffer {verdict.BufferBytes}");
        Assert.True(verdict.HeapBytes <= budgets.HeapCeiling, $"{label}: heap {verdict.HeapBytes}");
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
}

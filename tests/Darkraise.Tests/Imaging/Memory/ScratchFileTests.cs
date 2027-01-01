using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Memory;
using Xunit;

namespace Darkraise.Imaging.Tests.Memory;

[Collection("VerificationHooks")]
public sealed class ScratchFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("darkraise-imaging-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SpillAndReadBack_RoundTripsBytes()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-a", mm, ImagingProcess.DefaultApplicationName);
        var data = new byte[256 * 1024];
        new Random(7).NextBytes(data);
        long slot = scratch.Spill(data);
        Assert.Equal(data.Length, mm.Status.ScratchBytes);
        var back = new byte[data.Length];
        scratch.ReadBack(slot, back);
        Assert.Equal(data, back);
        scratch.Free(slot);
        Assert.Equal(0, mm.Status.ScratchBytes);
    }

    [Fact]
    public void FreedSlot_IsReusedForSameSizeClass()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-b", mm, ImagingProcess.DefaultApplicationName);
        long slot1 = scratch.Spill(new byte[64 * 1024]);
        scratch.Free(slot1);
        long slot2 = scratch.Spill(new byte[64 * 1024]);
        Assert.Equal(slot1, slot2);
    }

    [Fact]
    public void FileName_CarriesSessionId_ForOrphanHygiene()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-xyz", mm, ImagingProcess.DefaultApplicationName);
        Assert.Contains("session-xyz", Path.GetFileName(scratch.FilePath));
        Assert.True(File.Exists(scratch.FilePath));
    }

    [Fact]
    public void InjectedDiskFull_FreezesSpillAndThrowsTyped()
    {
        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.write=112:1" });
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-c", mm, ImagingProcess.DefaultApplicationName);
        var ex = Assert.Throws<ScratchStorageException>(() => scratch.Spill(new byte[64 * 1024]));
        Assert.Contains("scratch", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(mm.SpillFrozen);
        VerificationHooks.ResetForTests(new Dictionary<string, string?>());
    }

    [Fact]
    public void MixedSizeSpills_NeverStraddleSegment_RoundTrip()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-straddle", mm, ImagingProcess.DefaultApplicationName);

        // A 64 KiB slot misaligns _tail so a later 512 KiB slot would straddle the 64 MiB
        // segment boundary (64 KiB + 130 x 512 KiB ~= 66.6 MiB > 64 MiB) unless the allocator
        // bumps it to the next segment. Distinct per-block fills catch any cross-segment overrun.
        var slots = new List<(long Slot, byte[] Expected)>();

        var first = new byte[64 * 1024];
        Array.Fill(first, (byte)0x11);
        slots.Add((scratch.Spill(first), first));

        for (int i = 0; i < 130; i++)
        {
            var block = new byte[512 * 1024];
            Array.Fill(block, (byte)(i & 0xFF));
            slots.Add((scratch.Spill(block), block));
        }

        foreach (var (slot, expected) in slots)
        {
            var back = new byte[expected.Length];
            scratch.ReadBack(slot, back);
            Assert.Equal(expected, back);
        }
    }

    [Fact]
    public void ASpillPastTheLimit_IsRefused_WithoutFreezingSpill()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(
            _dir,
            "session-limit",
            mm,
            ImagingProcess.DefaultApplicationName,
            limitBytes: 128 * 1024
        );
        long first = scratch.Spill(new byte[64 * 1024]);
        scratch.Spill(new byte[64 * 1024]);

        var ex = Assert.Throws<ScratchStorageException>(() => scratch.Spill(new byte[64 * 1024]));

        Assert.Contains("limit", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(mm.SpillFrozen);
        scratch.Free(first);
        scratch.Spill(new byte[64 * 1024]); // room again once a slot is freed
        Assert.Equal(128 * 1024, mm.Status.ScratchBytes);
    }

    [Fact]
    public void AZeroLimit_MeansNoLimit()
    {
        var mm = new MemoryManager(512L * 1024 * 1024);
        using var scratch = new ScratchFile(_dir, "session-nolimit", mm, ImagingProcess.DefaultApplicationName, limitBytes: 0);

        for (int i = 0; i < 4; i++)
            scratch.Spill(new byte[64 * 1024]);

        Assert.Equal(4 * 64 * 1024, mm.Status.ScratchBytes);
    }

    [Fact]
    public void AFileThatCannotGrow_FreezesSpillAndThrowsTyped_AndLosesNoSlot()
    {
        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.grow=112:1" });
        try
        {
            var mm = new MemoryManager(512L * 1024 * 1024);
            using var scratch = new ScratchFile(_dir, "session-grow", mm, ImagingProcess.DefaultApplicationName);

            Assert.Throws<ScratchStorageException>(() => scratch.Spill(new byte[64 * 1024]));

            Assert.True(mm.SpillFrozen);
            Assert.Equal(0, scratch.ScratchBytes);
            Assert.Equal(0, scratch.Spill(new byte[64 * 1024]));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
        }
    }
}

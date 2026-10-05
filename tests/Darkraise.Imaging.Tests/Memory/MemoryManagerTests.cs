using Darkraise.Imaging.Memory;
using Xunit;

namespace Darkraise.Imaging.Tests.Memory;

file sealed class FakeHandler : IEvictionHandler
{
    public List<string> Calls;
    public string Name;
    public long ReleaseYield,
        SpillYield;

    public FakeHandler(string name, List<string> calls, long release, long spill)
    {
        Name = name;
        Calls = calls;
        ReleaseYield = release;
        SpillYield = spill;
    }

    public long TryRelease(long target)
    {
        Calls.Add($"{Name}.release");
        return ReleaseYield;
    }

    public long TrySpill(long target)
    {
        Calls.Add($"{Name}.spill");
        return SpillYield;
    }
}

public sealed class MemoryManagerTests
{
    [Fact]
    public void Accounting_IsExact()
    {
        var mm = new MemoryManager(budgetBytes: 1024 * 1024 * 1024);
        mm.DebitResident(500);
        mm.DebitScratch(200);
        mm.SetUndoBytes(50);
        Assert.Equal(new MemoryStatus(1024 * 1024 * 1024, 500, 200, 50), mm.Status);
        mm.CreditResident(500);
        Assert.Equal(0, mm.Status.ResidentBytes);
    }

    [Fact]
    public void EnsureBudget_EvictsInTierOrder_DerivedThenTilesThenUndo()
    {
        var mm = new MemoryManager(budgetBytes: 512L * 1024 * 1024); // clamp floor is 256 MiB
        var calls = new List<string>();
        mm.Register(
            "pyramids",
            new FakeHandler("derived", calls, release: 100, spill: 0),
            EvictionTier.DerivedData
        );
        mm.Register(
            "tiles",
            new FakeHandler("tiles", calls, release: 0, spill: 100),
            EvictionTier.LayerTiles
        );
        mm.Register(
            "undo",
            new FakeHandler("undo", calls, release: long.MaxValue, spill: 0),
            EvictionTier.UndoLog
        );
        mm.DebitResident(512L * 1024 * 1024); // exactly at budget
        mm.EnsureBudget(1024); // must reclaim
        Assert.Equal(
            new[] { "derived.release", "tiles.spill", "undo.spill", "undo.release" },
            calls.Take(4)
        );
    }

    [Fact]
    public void PressureChanged_RaisesOnThresholdTransition()
    {
        var mm = new MemoryManager(budgetBytes: 1000L * 1024 * 1024);
        var levels = new List<MemoryPressureLevel>();
        mm.PressureChanged += levels.Add;
        mm.DebitResident(900L * 1024 * 1024); // 90% → Elevated (threshold 85%)
        mm.DebitResident(80L * 1024 * 1024); // 98% → Critical (threshold 95%)
        mm.CreditResident(600L * 1024 * 1024); // back under → Normal
        Assert.Equal(
            new[]
            {
                MemoryPressureLevel.Elevated,
                MemoryPressureLevel.Critical,
                MemoryPressureLevel.Normal,
            },
            levels
        );
    }

    [Fact]
    public void BudgetBytes_ClampsToDocumentedMinimum()
    {
        var mm = new MemoryManager(budgetBytes: 1);
        Assert.Equal(256L * 1024 * 1024, mm.BudgetBytes);
    }
}

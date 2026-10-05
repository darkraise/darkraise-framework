namespace Darkraise.Imaging.Memory;

public interface IEvictionHandler
{
    long TrySpill(long targetBytes); // move to scratch, keep recoverable
    long TryRelease(long targetBytes); // drop regenerable / evict per own policy
}

public enum EvictionTier
{
    DerivedData = 0,
    LayerTiles = 1,
    UndoLog = 2,
}

public enum MemoryPressureLevel
{
    Normal,
    Elevated,
    Critical,
}

public readonly record struct MemoryStatus(
    long BudgetBytes,
    long ResidentBytes,
    long ScratchBytes,
    long UndoBytes
);

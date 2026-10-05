namespace Darkraise.Imaging.Memory;

public sealed class MemoryManager
{
    public const long MinimumBudgetBytes = 256L * 1024 * 1024;

    private readonly record struct Participant(
        string Name,
        IEvictionHandler Handler,
        EvictionTier Tier
    );

    private readonly List<Participant> _participants = new();
    private readonly Lock _gate = new();
    private long _budget,
        _resident,
        _scratch,
        _undo;
    private MemoryPressureLevel _lastLevel = MemoryPressureLevel.Normal;
    private bool _spillFrozen;

    public MemoryManager(long budgetBytes) => _budget = Math.Max(budgetBytes, MinimumBudgetBytes);

    public long BudgetBytes
    {
        get => Volatile.Read(ref _budget);
        set
        {
            Volatile.Write(ref _budget, Math.Max(value, MinimumBudgetBytes));
            RaisePressureIfChanged();
        }
    }

    public MemoryStatus Status =>
        new(
            BudgetBytes,
            Volatile.Read(ref _resident),
            Volatile.Read(ref _scratch),
            Volatile.Read(ref _undo)
        );
    public bool SpillFrozen => Volatile.Read(ref _spillFrozen);
    public event Action<MemoryPressureLevel>? PressureChanged;

    public IDisposable Register(string participant, IEvictionHandler handler, EvictionTier tier)
    {
        var p = new Participant(participant, handler, tier);
        lock (_gate)
        {
            _participants.Add(p);
            _participants.Sort((a, b) => a.Tier.CompareTo(b.Tier));
        }
        return new Registration(this, p);
    }

    internal void DebitResident(long bytes)
    {
        Interlocked.Add(ref _resident, bytes);
        RaisePressureIfChanged();
    }

    internal void CreditResident(long bytes)
    {
        Interlocked.Add(ref _resident, -bytes);
        RaisePressureIfChanged();
    }

    internal void DebitScratch(long bytes) => Interlocked.Add(ref _scratch, bytes);

    internal void CreditScratch(long bytes) => Interlocked.Add(ref _scratch, -bytes);

    internal void SetUndoBytes(long bytes) => Volatile.Write(ref _undo, bytes);

    internal void FreezeSpill()
    {
        Volatile.Write(ref _spillFrozen, true);
        RaisePressure(MemoryPressureLevel.Critical);
    }

    internal void EnsureBudget(long incomingBytes)
    {
        long over = Volatile.Read(ref _resident) + incomingBytes - BudgetBytes;
        if (over <= 0)
            return;
        Participant[] snapshot;
        lock (_gate)
            snapshot = _participants.ToArray();
        foreach (var p in snapshot) // tier order: release derived first
        {
            if (over <= 0)
                return;
            over -=
                p.Tier == EvictionTier.DerivedData
                    ? p.Handler.TryRelease(over)
                    : p.Handler.TrySpill(over);
        }
        foreach (var p in snapshot) // second pass: release the undo log only
        {
            if (over <= 0)
                return;
            if (p.Tier == EvictionTier.UndoLog)
                over -= p.Handler.TryRelease(over);
        }
        // Degradation is slower paging, never OOM (NFR-05): remaining overage is tolerated;
        // hard failure surfaces only from the scratch layer (Task 10).
    }

    private void RaisePressureIfChanged()
    {
        double ratio = (double)Volatile.Read(ref _resident) / BudgetBytes;
        var level =
            ratio >= 0.95 ? MemoryPressureLevel.Critical
            : ratio >= 0.85 ? MemoryPressureLevel.Elevated
            : MemoryPressureLevel.Normal;
        RaisePressure(level);
    }

    private void RaisePressure(MemoryPressureLevel level)
    {
        lock (_gate)
        {
            if (level == _lastLevel)
                return;
            _lastLevel = level;
        }
        try
        {
            PressureChanged?.Invoke(level);
        }
        catch
        { /* handlers must not break accounting (doc 00 event rule) */
        }
    }

    private sealed class Registration(MemoryManager owner, Participant p) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
                owner._participants.Remove(p);
        }
    }
}

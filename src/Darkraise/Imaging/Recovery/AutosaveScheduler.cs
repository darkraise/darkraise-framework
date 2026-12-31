using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Recovery;

// Interval driver for RecoveryManager.SnapshotNowAsync (doc 11 §Autosave & recovery store): a single
// 30-second-granularity timer polls every open document and snapshots the ones whose OWN AutosaveInterval
// has elapsed since their last tick. Per-document due times are tracked independently, so documents opened
// at different moments naturally desync from each other — no explicit offset bookkeeping is needed to
// satisfy the "staggered ticks" requirement.
internal sealed class AutosaveScheduler : IDisposable
{
    private static readonly TimeSpan Granularity = TimeSpan.FromSeconds(30);

    private readonly RecoveryManager _manager;
    private readonly DocumentManager _documents;
    private readonly TimeSpan _interval;
    private readonly Dictionary<DocumentId, DateTime> _dueAt = new();
    private readonly Lock _dueGate = new();
    private readonly Timer _timer;
    private int _disposed;

    public AutosaveScheduler(RecoveryManager manager, DocumentManager documents, TimeSpan interval)
    {
        _manager = manager;
        _documents = documents;
        _interval = interval;
        _timer = new Timer(OnTimer, null, Granularity, Granularity);
    }

    private void OnTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        _ = TickUntilDisposedAsync();
    }

    private async Task TickUntilDisposedAsync()
    {
        try
        {
            await TickAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The engine was disposed under this tick, which nobody awaits: there is no document left to snapshot.
        }
    }

    // Exposed for tests and production alike (the timer above is the only production caller): drives one
    // scheduler pass synchronously so tests never wait on the real 30 s/5 min cadence.
    internal Task TickAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var due = new List<DocumentId>();
        var docs = _documents.OpenDocuments;
        lock (_dueGate)
        {
            foreach (var doc in docs)
            {
                if (!doc.History.IsDirty)
                    continue;
                if (_dueAt.TryGetValue(doc.Id, out var at) && now < at)
                    continue;
                _dueAt[doc.Id] = now + _interval;
                due.Add(doc.Id);
            }
        }
        if (due.Count == 0)
            return Task.CompletedTask;
        var pending = new Task[due.Count];
        for (int i = 0; i < due.Count; i++)
            pending[i] = _manager.SnapshotNowAsync(due[i], ct);
        return Task.WhenAll(pending);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _timer.Dispose();
    }
}

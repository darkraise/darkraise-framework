using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// One connection's hold on a shared DatabaseStorage; the storage closes when its last lease is disposed.
[Experimental("DRDATA001")]
internal sealed class StorageLease(DatabaseStorage storage, bool isReadOnly) : IAsyncDisposable
{
    private int _disposed;

    public DatabaseStorage Storage { get; } = storage;

    public bool IsReadOnly { get; } = isReadOnly;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            await Storage.LeaveAsync(IsReadOnly).ConfigureAwait(false);
    }
}

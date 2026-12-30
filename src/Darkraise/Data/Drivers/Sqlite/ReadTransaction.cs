using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;

namespace Darkraise.Data.Drivers.Sqlite;

// A read of the database as the last commit before it left it. In rollback mode a commit or spill waits for it to end;
// in WAL mode later commits go on beside it, unseen (D8).
[Experimental("DRDATA001")]
internal sealed class ReadTransaction : IDisposable, IPageSource
{
    private readonly SqliteEngine _engine;
    private readonly Snapshot _snapshot;
    private int _ended;

    internal ReadTransaction(SqliteEngine engine, Snapshot snapshot)
    {
        _engine = engine;
        _snapshot = snapshot;
    }

    public PageStore Store => _engine.Store;

    public DatabaseHeader Header => _snapshot.Header;

    public uint PageCount => _snapshot.PageCount;

    public int UsableSize => _snapshot.Header.UsableSize;

    public DatabaseLimits Limits => _engine.Store.Limits;

    public uint LockBytePage => _engine.Store.LockBytePage;

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_ended != 0, this);
        _engine.Storage.ThrowIfFailed();
        return _engine.Store.GetPageAsync(_snapshot, number, cancellationToken);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _ended, 1) == 0)
            _engine.EndRead(_snapshot);
    }
}

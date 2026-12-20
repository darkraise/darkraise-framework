using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;

namespace Darkraise.Data.Drivers.Sqlite;

// A read of the committed database; in rollback mode a commit or spill waits for it to end (D8).
[Experimental("DRDATA001")]
internal sealed class ReadTransaction : IDisposable
{
    private readonly SqliteEngine _engine;
    private int _ended;

    internal ReadTransaction(SqliteEngine engine) => _engine = engine;

    public PageStore Store => _engine.Store;

    public DatabaseHeader Header => _engine.Store.Header;

    public uint PageCount => _engine.Store.PageCount;

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_ended != 0, this);
        _engine.Storage.ThrowIfFailed();
        return _engine.Store.GetPageAsync(number, cancellationToken);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _ended, 1) == 0)
            _engine.Gate.ExitRead();
    }
}

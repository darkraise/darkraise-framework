using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// One open file of a SqliteFileSystem. A read past the end returns fewer bytes than asked; locks follow the file
// system's LockScope, and a lock that conflicts with another holder throws IOException.
[Experimental("DRDATA001")]
internal abstract class SqliteFile(SqliteFileSystem fileSystem) : IDisposable
{
    public SqliteFileSystem FileSystem { get; } = fileSystem;

    public abstract bool IsReadOnly { get; }

    public abstract ValueTask<int> ReadAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken);

    public abstract ValueTask WriteAsync(long offset, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);

    public abstract ValueTask<long> GetLengthAsync(CancellationToken cancellationToken);

    public abstract ValueTask SyncAsync(CancellationToken cancellationToken);

    public async ValueTask TruncateAsync(long length, CancellationToken cancellationToken) =>
        await FileSystem.RetryAsync(() => TruncateCore(length), cancellationToken).ConfigureAwait(false);

    public abstract void Lock(long offset, long length);

    public abstract void Unlock(long offset, long length);

    public abstract void Dispose();

    protected abstract bool TruncateCore(long length);
}

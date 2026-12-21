using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Data.Drivers.Sqlite;

// One connection's handle on the engine of a database file; the engine, shared by every handle of the process on that
// file, closes with the last handle (D1).
[Experimental("DRDATA001")]
internal sealed class SqliteDatabase : IAsyncDisposable
{
    private readonly StorageLease _lease;

    private SqliteDatabase(StorageLease lease, SqliteEngine engine)
    {
        _lease = lease;
        Engine = engine;
    }

    public SqliteEngine Engine { get; }

    public bool IsReadOnly => _lease.IsReadOnly;

    public static ValueTask<SqliteDatabase> OpenAsync(
        string path,
        SqliteEngineOptions options,
        CancellationToken cancellationToken
    ) => OpenAsync(OsFileSystem.Instance, path, options, cancellationToken);

    public static async ValueTask<SqliteDatabase> OpenAsync(
        SqliteFileSystem fileSystem,
        string name,
        SqliteEngineOptions options,
        CancellationToken cancellationToken
    )
    {
        StorageLease lease = await DatabaseStorage
            .OpenAsync(fileSystem, name, options.Storage, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            SqliteEngine engine = await lease
                .Storage.GetEngineAsync(token => SqliteEngine.CreateAsync(lease.Storage, options, token), cancellationToken)
                .ConfigureAwait(false);
            return new SqliteDatabase(lease, engine);
        }
        catch
        {
            await lease.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public ValueTask<ReadTransaction> BeginReadAsync(CancellationToken cancellationToken) =>
        Engine.BeginReadAsync(cancellationToken);

    public ValueTask<WriteTransaction> BeginWriteAsync(CancellationToken cancellationToken) =>
        Writable().BeginWriteAsync(cancellationToken);

    // Moves the database into WAL mode, or back to a rollback journal, and records it in the file, as PRAGMA journal_mode
    // does; a no-op when it is there already. It waits for every transaction of the process to end, up to the busy
    // timeout.
    public ValueTask SwitchToWalAsync(CancellationToken cancellationToken) =>
        Writable().SwitchAsync(toWal: true, cancellationToken);

    public ValueTask SwitchToRollbackAsync(CancellationToken cancellationToken) =>
        Writable().SwitchAsync(toWal: false, cancellationToken);

    // Copies what readers allow of the write-ahead log into the database file; nothing in rollback mode.
    public ValueTask<CheckpointResult> CheckpointAsync(CancellationToken cancellationToken) =>
        Writable().CheckpointAsync(cancellationToken);

    public ValueTask DisposeAsync() => _lease.DisposeAsync();

    private SqliteEngine Writable() => IsReadOnly ? throw StorageErrors.ReadOnly() : Engine;
}

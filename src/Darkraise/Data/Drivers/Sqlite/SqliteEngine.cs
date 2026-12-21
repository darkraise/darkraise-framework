using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite;

// The engine of one database file, shared by every connection of the process on it (D1): the committed pages, the
// rollback journal and the in-process gate. Building it rolls a hot journal back first (D5); a read-only storage
// refuses one (D3).
[Experimental("DRDATA001")]
internal sealed class SqliteEngine : IAsyncDisposable
{
    private SqliteEngine(DatabaseStorage storage, PageStore store, RollbackJournal journal, SqliteEngineOptions options)
    {
        Storage = storage;
        Store = store;
        Journal = journal;
        Options = options;
        Gate = new TransactionGate(options.BusyTimeout);
    }

    public DatabaseStorage Storage { get; }

    public PageStore Store { get; }

    public RollbackJournal Journal { get; }

    public TransactionGate Gate { get; }

    public SqliteEngineOptions Options { get; }

    internal static async ValueTask<SqliteEngine> CreateAsync(
        DatabaseStorage storage,
        SqliteEngineOptions options,
        CancellationToken cancellationToken
    )
    {
        string journalPath = storage.Path + "-journal";
        var journal = new RollbackJournal(storage.FileSystem, journalPath, options.JournalMode, options.Warning);
        try
        {
            if (await RollbackJournal.IsHotAsync(storage.FileSystem, journalPath, cancellationToken).ConfigureAwait(false))
            {
                if (storage.IsReadOnly)
                    throw StorageErrors.NeedsRecovery();
                await journal.RecoverAsync(storage.File, options.LockOffset, cancellationToken).ConfigureAwait(false);
                await storage.RefreshChangeCounterAsync(cancellationToken).ConfigureAwait(false);
            }
            PageStore store = await PageStore
                .OpenAsync(storage.File, options.Pager, options.NewPageSize, cancellationToken)
                .ConfigureAwait(false);
            return new SqliteEngine(storage, store, journal, options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            journal.Dispose();
            throw StorageErrors.Io(e);
        }
        catch
        {
            journal.Dispose();
            throw;
        }
    }

    public async ValueTask<ReadTransaction> BeginReadAsync(CancellationToken cancellationToken)
    {
        Storage.ThrowIfFailed();
        await Gate.EnterReadAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Gate.ExitRead();
            throw;
        }
        return new ReadTransaction(this);
    }

    public async ValueTask<WriteTransaction> BeginWriteAsync(CancellationToken cancellationToken)
    {
        Storage.ThrowIfFailed();
        if (Store.Header.IsAutoVacuum)
            throw SqliteFormat.Malformed("the database uses auto-vacuum, which this engine reads but does not write");
        await Gate.EnterWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Gate.ExitWrite();
            throw;
        }
        var writer = new PageWriter(Store, Journal, Storage.FileSystem, Options.SubJournalMemoryBytes);
        return new WriteTransaction(this, writer);
    }

    // D2, before a spill or a commit writes: the locks, the change counter, and the journal this transaction wrote.
    // A failure marks the engine lost, so the cache is dropped and nothing more is written.
    internal async ValueTask CheckBeforeWriteAsync(CancellationToken cancellationToken)
    {
        await EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
        bool unchanged;
        try
        {
            unchanged = !Journal.IsActive || await Journal.IsUnchangedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw StorageErrors.Io(e);
        }
        if (!unchanged)
        {
            Store.ClearCache();
            throw Storage.Fail(StorageErrors.JournalChanged);
        }
    }

    // Marks the engine as refusing every call until the last connection closes (D13), dropping its cache.
    internal void Refuse(string reason)
    {
        Store.ClearCache();
        Storage.Fail(reason);
    }

    public ValueTask DisposeAsync()
    {
        Journal.Dispose();
        return ValueTask.CompletedTask;
    }

    private async ValueTask EnsureLocksAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Storage.EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseConnectionException)
        {
            Store.ClearCache();
            throw;
        }
    }
}

using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Data.Drivers.Sqlite;

// The engine of one database file, shared by every connection of the process on it (D1): the committed pages, the
// rollback journal or the write-ahead log, and the in-process gate. Building it rolls a hot journal back first (D5),
// which a read-only storage refuses (D3), and then recovers the log (D7).
[Experimental("DRDATA001")]
internal sealed class SqliteEngine : IAsyncDisposable
{
    private readonly ReadOnlyLog? _readOnlyLog;
    private DatabaseException? _checkpointFailure;

    private SqliteEngine(
        DatabaseStorage storage,
        PageStore store,
        RollbackJournal journal,
        WriteAheadLog? log,
        ReadOnlyLog? readOnlyLog,
        SqliteEngineOptions options
    )
    {
        Storage = storage;
        Store = store;
        Journal = journal;
        Log = log;
        _readOnlyLog = readOnlyLog;
        Options = options;
        Gate = new TransactionGate(options.BusyTimeout);
    }

    public DatabaseStorage Storage { get; }

    public PageStore Store { get; }

    public RollbackJournal Journal { get; }

    // The log of a writable engine in WAL mode.
    public WriteAheadLog? Log { get; private set; }

    public bool IsWal => Log is not null || _readOnlyLog is not null;

    public TransactionGate Gate { get; }

    public SqliteEngineOptions Options { get; }

    private string LogPath => LogPathOf(Storage);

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
                // SQLite's rule: beside a database without pages the journal is left from a deleted database that had
                // this name, and playing it back would bring a part of that one back.
                if (await storage.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) == 0)
                {
                    if (!storage.IsReadOnly)
                        await journal.DiscardAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    if (storage.IsReadOnly)
                        throw StorageErrors.NeedsRecovery();
                    await journal.RecoverAsync(storage.File, options.LockOffset, cancellationToken).ConfigureAwait(false);
                    await storage.RefreshChangeCounterAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            return await CreateAsync(storage, journal, options, cancellationToken).ConfigureAwait(false);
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
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
            Snapshot snapshot = _readOnlyLog is null
                ? Log?.EnterRead() ?? Store.Current
                : await _readOnlyLog.RefreshAsync(Gate, cancellationToken).ConfigureAwait(false);
            return new ReadTransaction(this, snapshot);
        }
        catch (Exception e)
        {
            Gate.ExitRead();
            if (e is IOException or UnauthorizedAccessException)
                throw StorageErrors.Io(e);
            throw;
        }
    }

    internal void EndRead(Snapshot snapshot)
    {
        Log?.ExitRead(snapshot);
        Gate.ExitRead();
    }

    public async ValueTask<WriteTransaction> BeginWriteAsync(CancellationToken cancellationToken)
    {
        await EnterWriteAsync(cancellationToken).ConfigureAwait(false);
        PageWriter writer = Log is null
            ? NewJournalWriter()
            : new LogPageWriter(Store, Log, Storage.FileSystem, Options.SubJournalMemoryBytes, CutLogAsync);
        return new WriteTransaction(this, writer);
    }

    // The switch is a commit of page 1's two version bytes through the rollback journal, in both directions, under the
    // exclusive state. Going in, the log exists and is empty before it; going out, every frame is in the database file
    // and the log cut to nothing before it, so a crash on either side leaves a database that opens in one of the modes.
    // SQLite counts an empty log as absent, so a delete that is lost or fails does no harm.
    internal async ValueTask SwitchAsync(bool toWal, CancellationToken cancellationToken)
    {
        await EnterWriteAsync(cancellationToken).ConfigureAwait(false);
        WriteTransaction? transaction = null;
        WriteAheadLog? entered = null;
        try
        {
            if (IsWal == toWal)
                return;
            if (!await Gate.TryEnterExclusiveAsync(cancellationToken).ConfigureAwait(false))
                throw StorageErrors.Busy();
            // The wait for the readers may have been long.
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (toWal)
            {
                entered = await WriteAheadLog.CreateAsync(Store, LogPath, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await Log!.EmptyAsync(CancellationToken.None).ConfigureAwait(false);
                await Storage.RefreshChangeCounterAsync(CancellationToken.None).ConfigureAwait(false);
            }
            transaction = new WriteTransaction(this, NewJournalWriter())
            {
                Committed = async () =>
                {
                    WriteAheadLog? left = Log;
                    Log = entered;
                    if (left is not null)
                    {
                        left.Dispose();
                        await DeleteEmptyLogAsync().ConfigureAwait(false);
                    }
                },
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Store.ClearCache();
            throw StorageErrors.Io(e);
        }
        finally
        {
            if (transaction is null)
                Gate.ExitWrite();
        }
        try
        {
            await using (transaction.ConfigureAwait(false))
            {
                byte[] one = await transaction.GetWritablePageAsync(1, CancellationToken.None).ConfigureAwait(false);
                one[DatabaseHeader.WriteVersionOffset] = one[DatabaseHeader.ReadVersionOffset] = (byte)(toWal ? 2 : 1);
                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!ReferenceEquals(Log, entered))
                entered?.Dispose();
        }
    }

    internal async ValueTask<CheckpointResult> CheckpointAsync(CancellationToken cancellationToken)
    {
        Storage.ThrowIfFailed();
        await Gate.EnterWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Log is not { } log)
                return default;
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await log.CheckpointAsync(CancellationToken.None).ConfigureAwait(false);
            return new CheckpointResult(log.Frames, log.CopiedFrames, Interlocked.Exchange(ref _checkpointFailure, null));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Store.ClearCache();
            throw StorageErrors.Io(e);
        }
        finally
        {
            Gate.ExitWrite();
        }
    }

    // The automatic checkpoint (D7), inside the committing transaction's hold on the write gate. The commit is durable,
    // so a failure is reported as a warning and by the next explicit checkpoint, never by the commit; the frames are
    // still in the log, and a later checkpoint copies them again.
    internal async ValueTask CheckpointAfterCommitAsync()
    {
        if (Log is not { } log || log.Frames < Options.AutoCheckpointFrames)
            return;
        try
        {
            await CheckFilesAsync(CancellationToken.None).ConfigureAwait(false);
            await log.CheckpointAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DatabaseException)
        {
            Store.ClearCache();
            _checkpointFailure = e as DatabaseException ?? StorageErrors.Io(e);
            Options.Warning?.Invoke("An automatic checkpoint of the write-ahead log failed; the commit before it stands.");
        }
    }

    // D2, before a spill or a commit writes: as at a transaction's start, and in a transaction with a rollback journal
    // that the journal is still the one it wrote.
    internal async ValueTask CheckBeforeWriteAsync(CancellationToken cancellationToken)
    {
        if (!Journal.IsActive)
        {
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        await EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
        await CheckAsync(Journal.IsUnchangedAsync(cancellationToken), StorageErrors.JournalChanged).ConfigureAwait(false);
    }

    // D2, before the journal's first header and before each record. Under dropped locks another process's journal is the
    // same file, because the engine keeps it, and nothing may be written into that one.
    internal async ValueTask CheckBeforeJournalAsync(CancellationToken cancellationToken)
    {
        if (!Journal.IsActive)
        {
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        RetakeLocks();
        await CheckAsync(Journal.HasOwnHeaderAsync(cancellationToken), StorageErrors.JournalChanged).ConfigureAwait(false);
    }

    // D2, before a rollback writes the original pages back and finalizes the journal. The change counter is not looked
    // at: a commit that failed may have written its own. Whoever changed the database meanwhile rolled the journal back
    // or wrote its own over it first.
    internal async ValueTask CheckBeforeRollbackAsync()
    {
        if (!Journal.IsActive)
            return;
        RetakeLocks();
        await CheckAsync(Journal.IsUnchangedAsync(CancellationToken.None), StorageErrors.JournalChanged).ConfigureAwait(false);
    }

    // Marks the engine as refusing every call until the last connection closes (D13), dropping its cache.
    internal void Refuse(string reason)
    {
        Store.ClearCache();
        Storage.Fail(reason);
    }

    // The last close checkpoints the log and cuts it to nothing (D7), unless the engine is lost or refusing calls. A
    // failure leaves the log for the next open to recover.
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Log is { IsEmpty: false } log && !Storage.IsFailed && !Gate.HasWriter)
            {
                await CheckFilesAsync(CancellationToken.None).ConfigureAwait(false);
                await log.EmptyAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DatabaseException)
        {
            Options.Warning?.Invoke("The checkpoint at the last close failed; the next open recovers the write-ahead log.");
        }
        finally
        {
            Log?.Dispose();
            _readOnlyLog?.Dispose();
            Journal.Dispose();
        }
    }

    private static string LogPathOf(DatabaseStorage storage) => storage.Path + "-wal";

    // SQLite reads a log whenever one is there, whatever mode the header names. A log beside an empty database belongs to
    // another one and is emptied, or the first commit would bring it back to life; a log with commits beside a database
    // in rollback mode is copied into it first.
    private static async ValueTask<SqliteEngine> CreateAsync(
        DatabaseStorage storage,
        RollbackJournal journal,
        SqliteEngineOptions options,
        CancellationToken cancellationToken
    )
    {
        SqliteFileSystem fileSystem = storage.FileSystem;
        string path = LogPathOf(storage);
        SqliteFile? file = null;
        try
        {
            if (fileSystem.Exists(path))
            {
                SqliteOpenMode mode = storage.IsReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite;
                file = await fileSystem.OpenAsync(path, mode, cancellationToken).ConfigureAwait(false);
            }
            ScannedLog? found = file is null
                ? null
                : await ScannedLog.ReadAsync(file, storage.IsReadOnly, cancellationToken).ConfigureAwait(false);
            PageStore store = await PageStore
                .OpenAsync(storage.File, options.Pager, options.NewPageSize, found, cancellationToken)
                .ConfigureAwait(false);
            WriteAheadLog? log = null;
            ReadOnlyLog? readOnlyLog = null;
            bool wal = store.Header.ReadVersion == 2;
            if (storage.IsReadOnly)
            {
                if (wal || store.Current.Log is not null)
                    readOnlyLog = new ReadOnlyLog(store, path, file, found);
            }
            else if (store.PageCount == 0)
            {
                if (file is not null)
                    await WriteAheadLog.EmptyFileAsync(file, cancellationToken).ConfigureAwait(false);
            }
            else if (wal || store.Current.Log is not null)
            {
                file ??= await fileSystem
                    .OpenAsync(path, SqliteOpenMode.ReadWriteCreate, cancellationToken)
                    .ConfigureAwait(false);
                log = await WriteAheadLog.OpenAsync(store, file, path, found, cancellationToken).ConfigureAwait(false);
                if (!wal)
                {
                    await log.EmptyAsync(cancellationToken).ConfigureAwait(false);
                    await storage.RefreshChangeCounterAsync(cancellationToken).ConfigureAwait(false);
                    log = null;
                }
            }
            if (log is null && readOnlyLog is null)
                file?.Dispose();
            var engine = new SqliteEngine(storage, store, journal, log, readOnlyLog, options);
            // A process that ended inside a transaction left them.
            if (log is not null && found is { HasUncommittedFrames: true })
                await engine.CutLogAsync().ConfigureAwait(false);
            return engine;
        }
        catch
        {
            file?.Dispose();
            throw;
        }
    }

    private async ValueTask EnterWriteAsync(CancellationToken cancellationToken)
    {
        Storage.ThrowIfFailed();
        if (Store.Header.IsAutoVacuum)
            throw SqliteFormat.Malformed("the database uses auto-vacuum, which this engine reads but does not write");
        await Gate.EnterWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CheckFilesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Gate.ExitWrite();
            throw;
        }
    }

    private JournalPageWriter NewJournalWriter() =>
        new(Store, Journal, Storage.FileSystem, Options.SubJournalMemoryBytes, CheckBeforeJournalAsync);

    // Cuts the frames behind the last commit, which every transaction's check would read through. They are no part of the
    // database, so a failure is only reported; an engine the check before it (D2) found lost says so at its next call.
    private async ValueTask CutLogAsync()
    {
        try
        {
            await CheckFilesAsync(CancellationToken.None).ConfigureAwait(false);
            await Log!.CutAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DatabaseException)
        {
            Options.Warning?.Invoke(
                "The write-ahead log could not be cut to its last commit; the next commit overwrites the rest."
            );
        }
    }

    private async ValueTask DeleteEmptyLogAsync()
    {
        try
        {
            await Storage.FileSystem.DeleteAsync(LogPath, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Options.Warning?.Invoke("The empty write-ahead log could not be deleted after the database left WAL mode.");
        }
    }

    // D2 at a transaction's start and before a checkpoint: the locks taken again and, with them, that no other process
    // wrote meanwhile, by the file's change counter and a hot journal it left in rollback mode, and by the log in WAL
    // mode. A failure marks the engine lost, so the cache is dropped and nothing more is written. A read-only engine in
    // WAL mode follows the log's changes instead (D3).
    private async ValueTask CheckFilesAsync(CancellationToken cancellationToken)
    {
        if (!IsWal)
        {
            await EnsureLocksAsync(cancellationToken).ConfigureAwait(false);
            // No journal of this engine is hot here: one that is belongs to a transaction holding the exclusive state.
            await CheckAsync(JournalIsColdAsync(cancellationToken), StorageErrors.JournalLeft).ConfigureAwait(false);
            return;
        }
        RetakeLocks();
        if (Log is not null)
            await CheckAsync(Log.IsUnchangedAsync(cancellationToken), StorageErrors.LogChanged).ConfigureAwait(false);
    }

    // A read-only open leaves the journal it finds beside a database without pages, which belongs to another database.
    private async ValueTask<bool> JournalIsColdAsync(CancellationToken cancellationToken)
    {
        if (!await RollbackJournal.IsHotAsync(Storage.FileSystem, Journal.Path, cancellationToken).ConfigureAwait(false))
            return true;
        return Storage.IsReadOnly && await Storage.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) == 0;
    }

    private async ValueTask CheckAsync(ValueTask<bool> check, string reason)
    {
        bool passed;
        try
        {
            passed = await check.ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw StorageErrors.Io(e);
        }
        if (!passed)
            throw Lost(reason);
    }

    private void RetakeLocks()
    {
        try
        {
            Storage.RetakeLocks();
        }
        catch (DatabaseConnectionException)
        {
            Store.ClearCache();
            throw;
        }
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

    private DatabaseConnectionException Lost(string reason)
    {
        Store.ClearCache();
        return Storage.Fail(reason);
    }
}

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// One open database file, shared by every connection of the process that opens it (D1): one handle, its locks held
// from the first open to the last close. The registry keys it by file system and canonical path. A read-only open of
// a path with a read-write storage joins it read-only; a read-write open of a path with a read-only storage is refused
// until that storage closes, because under POSIX closing the read-only handle after an upgrade would drop the new
// handle's locks (D3). A storage that failed (lost locks, a change made elsewhere) refuses every call and every new
// open until its last lease is disposed.
[Experimental("DRDATA001")]
internal sealed class DatabaseStorage : IAsyncDisposable
{
    private const int ChangeCounterOffset = 24;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<RegistryKey, Entry> Entries = [];

    private readonly RegistryKey _key;
    private readonly DatabaseLocks _locks;
    private readonly bool _unwritable;
    private readonly SemaphoreSlim _engineGate = new(1, 1);
    private uint _changeCounter;
    private IAsyncDisposable? _engine;
    private int _readWrite;
    private int _readOnly;
    private volatile string? _failure;

    private DatabaseStorage(RegistryKey key, SqliteFile file, DatabaseLocks locks, bool unwritable, uint changeCounter)
    {
        _key = key;
        File = file;
        _locks = locks;
        _unwritable = unwritable;
        _changeCounter = changeCounter;
    }

    public SqliteFileSystem FileSystem => _key.FileSystem;

    public string Path => _key.Path;

    public SqliteFile File { get; }

    public bool IsReadOnly => File.IsReadOnly;

    public bool IsFailed => _failure is not null;

    public static async ValueTask<StorageLease> OpenAsync(
        SqliteFileSystem fileSystem,
        string path,
        StorageOptions options,
        CancellationToken cancellationToken
    )
    {
        var key = new RegistryKey(fileSystem, fileSystem.Canonicalize(path));
        while (true)
        {
            Task? pending = null;
            TaskCompletionSource? mine = null;
            lock (Gate)
            {
                if (Entries.TryGetValue(key, out Entry? entry))
                {
                    if (entry.Storage is { } shared)
                        return shared.Join(options.ReadOnly);
                    pending = entry.Pending!.Task;
                }
                else
                {
                    mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Entries[key] = new Entry { Pending = mine };
                }
            }
            if (pending is not null)
            {
                await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            DatabaseStorage? storage = null;
            StorageLease? lease = null;
            try
            {
                storage = await CreateAsync(key, options, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // The opener joins before any other open can see the storage, so no other lease's close disposes it first.
                lock (Gate)
                {
                    if (storage is null)
                    {
                        Entries.Remove(key);
                    }
                    else
                    {
                        Entries[key] = new Entry { Storage = storage };
                        lease = storage.Join(options.ReadOnly);
                    }
                }
                mine!.SetResult();
            }
            return lease!;
        }
    }

    // D2: before the engine trusts the file at a transaction's start, a commit, a spill or a checkpoint. Under POSIX the
    // locks are taken again; on every system the file change counter must still be the engine's own.
    public async ValueTask EnsureLocksAsync(CancellationToken cancellationToken)
    {
        RetakeLocks();
        uint counter;
        try
        {
            counter = await ReadChangeCounterAsync(File, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
        if (counter != _changeCounter)
            throw Fail(StorageErrors.ChangedElsewhere);
    }

    // D2's half for WAL mode, where a checkpoint moves the change counter and the log is checked instead.
    public void RetakeLocks()
    {
        ThrowIfFailed();
        if (!_locks.Retake())
            throw Fail(StorageErrors.LocksLost);
    }

    // The engine built over this storage once, by the first open, and closed before the file at the last close.
    public async ValueTask<T> GetEngineAsync<T>(Func<CancellationToken, ValueTask<T>> create, CancellationToken cancellationToken)
        where T : class, IAsyncDisposable
    {
        await _engineGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfFailed();
            return (T)(_engine ??= await create(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            _engineGate.Release();
        }
    }

    // The change counter the engine wrote; D2's check compares the file's with it.
    public void ExpectChangeCounter(uint counter) => _changeCounter = counter;

    // After a hot journal's rollback the file holds its counter from before the rolled-back transaction.
    public async ValueTask RefreshChangeCounterAsync(CancellationToken cancellationToken) =>
        _changeCounter = await ReadChangeCounterAsync(File, cancellationToken).ConfigureAwait(false);

    public void ThrowIfFailed()
    {
        if (_failure is { } reason)
            throw StorageErrors.Failed(reason);
    }

    // Marks the storage failed: every later call and open fails with the reason until the last lease is disposed.
    public DatabaseConnectionException Fail(string reason)
    {
        lock (Gate)
            _failure ??= reason;
        return StorageErrors.Failed(_failure);
    }

    // The last lease closes the engine, whose own last work may take a while (a checkpoint), and then the file. An open
    // of the path meanwhile waits for that, so the process never has two handles on it.
    internal async ValueTask LeaveAsync(bool readOnly)
    {
        TaskCompletionSource closing;
        lock (Gate)
        {
            if (readOnly)
                _readOnly--;
            else
                _readWrite--;
            if (_readOnly + _readWrite > 0)
                return;
            closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Entries[_key] = new Entry { Pending = closing };
        }
        try
        {
            await DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (Gate)
                Entries.Remove(_key);
            closing.SetResult();
        }
    }

    // Called once, by the last lease's LeaveAsync.
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_engine is not null)
                await _engine.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _engineGate.Dispose();
            File.Dispose();
        }
    }

    private StorageLease Join(bool readOnly)
    {
        lock (Gate)
        {
            ThrowIfFailed();
            if (!readOnly && IsReadOnly && !_unwritable)
                throw StorageErrors.OpenReadOnlyHere();
            readOnly |= IsReadOnly;
            if (readOnly)
                _readOnly++;
            else
                _readWrite++;
            return new StorageLease(this, readOnly);
        }
    }

    private static async ValueTask<DatabaseStorage> CreateAsync(
        RegistryKey key,
        StorageOptions options,
        CancellationToken cancellationToken
    )
    {
        SqliteFileSystem fileSystem = key.FileSystem;
        bool exists = fileSystem.Exists(key.Path);
        if (options.ReadOnly && !exists)
            throw StorageErrors.Missing();
        SqliteFile file;
        bool unwritable = false;
        try
        {
            if (options.ReadOnly)
            {
                file = await fileSystem
                    .OpenDatabaseAsync(key.Path, SqliteOpenMode.ReadOnly, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                try
                {
                    SqliteOpenMode mode = exists ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate;
                    file = await fileSystem.OpenDatabaseAsync(key.Path, mode, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (exists && SqliteFileSystem.IsUnwritable(e))
                {
                    file = await fileSystem
                        .OpenDatabaseAsync(key.Path, SqliteOpenMode.ReadOnly, cancellationToken)
                        .ConfigureAwait(false);
                    unwritable = true;
                }
            }
        }
        catch (FileNotFoundException)
        {
            throw StorageErrors.Missing();
        }
        catch (IOException e) when (SqliteFileSystem.IsLockConflict(e))
        {
            throw StorageErrors.Busy();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw StorageErrors.Io(e);
        }

        try
        {
            var locks = new DatabaseLocks(file, options.LockOffset);
            await locks.AcquireAsync(options.BusyTimeout, cancellationToken).ConfigureAwait(false);
            uint counter = await ReadChangeCounterAsync(file, cancellationToken).ConfigureAwait(false);
            return new DatabaseStorage(key, file, locks, unwritable, counter);
        }
        catch (IOException e)
        {
            file.Dispose();
            throw StorageErrors.Io(e);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    // The header's file change counter; zero for a file too short to hold one, such as a new empty file.
    private static async ValueTask<uint> ReadChangeCounterAsync(SqliteFile file, CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[4];
        int read = await file.ReadAsync(ChangeCounterOffset, bytes, cancellationToken).ConfigureAwait(false);
        return read == bytes.Length ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : 0;
    }

    private sealed class Entry
    {
        // The path is being opened, or closed by its last lease.
        public TaskCompletionSource? Pending { get; init; }

        public DatabaseStorage? Storage { get; init; }
    }

    private readonly record struct RegistryKey(SqliteFileSystem FileSystem, string Path)
    {
        public bool Equals(RegistryKey other) =>
            ReferenceEquals(FileSystem, other.FileSystem) && FileSystem.PathComparer.Equals(Path, other.Path);

        public override int GetHashCode() => HashCode.Combine(FileSystem, FileSystem.PathComparer.GetHashCode(Path));
    }
}

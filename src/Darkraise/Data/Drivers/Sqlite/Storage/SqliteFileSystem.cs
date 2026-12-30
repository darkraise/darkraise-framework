using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// The engine's only way to the disk (D12): the real file system and the in-memory FaultFileSystem of the tests.
// Opens, deletes and truncates retry a sharing violation or an access denial where RetriesTransientErrors says so, as
// native SQLite's winRetryIoerr does on Windows for a scanner or indexer holding a file it has just closed.
[Experimental("DRDATA001")]
internal abstract class SqliteFileSystem
{
    public const int TransientRetries = 10;

    private static readonly TimeSpan RetryStep = TimeSpan.FromMilliseconds(25);

    public abstract LockScope LockScope { get; }

    public abstract StringComparer PathComparer { get; }

    // The name the registry keys an engine by: for the real file system the full path with every symbolic link
    // resolved; a path that does not exist yet keeps its missing part as written.
    public abstract string Canonicalize(string path);

    public abstract bool Exists(string path);

    // Whether the super-journal a hot journal names is there (D5), as SQLite's unixAccess answers it: a regular file
    // counts only when it is not empty, anything else that exists counts. The name comes from an untrusted file, so it
    // is never opened; a name the system will not look at safely, or cannot, counts as present, and the journal is
    // rolled back, as SQLite rolls back when it cannot trust the name.
    public abstract bool SuperJournalPresent(string name);

    protected virtual bool RetriesTransientErrors => false;

    // The database file, which a system without byte-range locks opens for itself alone (D4).
    public ValueTask<SqliteFile> OpenDatabaseAsync(string path, SqliteOpenMode mode, CancellationToken cancellationToken) =>
        RetryAsync(() => OpenCore(path, mode, database: true), cancellationToken);

    // Any other file, such as a journal or a log: always shared, because D2's checks open it again through its path.
    public ValueTask<SqliteFile> OpenAsync(string path, SqliteOpenMode mode, CancellationToken cancellationToken) =>
        RetryAsync(() => OpenCore(path, mode, database: false), cancellationToken);

    // A scratch file only this engine reads, deleted when it is disposed: the sub-journal past its memory budget.
    public abstract ValueTask<SqliteFile> OpenTemporaryAsync(CancellationToken cancellationToken);

    public async ValueTask DeleteAsync(string path, CancellationToken cancellationToken) =>
        await RetryAsync(() => DeleteCore(path), cancellationToken).ConfigureAwait(false);

    internal async ValueTask<T> RetryAsync<T>(Func<T> operation, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (Exception e) when (RetriesTransientErrors && attempt < TransientRetries && IsSharingOrAccess(e))
            {
                await DelayAsync(RetryStep * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    protected abstract SqliteFile OpenCore(string path, SqliteOpenMode mode, bool database);

    // Returns true so that RetryAsync has a value to carry; a missing file is not an error.
    protected abstract bool DeleteCore(string path);

    protected virtual ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        new(Task.Delay(delay, cancellationToken));

    // ERROR_ACCESS_DENIED and ERROR_SHARING_VIOLATION, in an HRESULT or as the bare code.
    internal static bool IsSharingOrAccess(Exception exception) =>
        exception is UnauthorizedAccessException || exception is IOException { HResult: var h } && (h & 0xFFFF) is 5 or 32;

    // A byte-range lock held by someone else: EAGAIN or EACCES from fcntl, EWOULDBLOCK on BSD, ERROR_LOCK_VIOLATION
    // and ERROR_SHARING_VIOLATION on Windows.
    internal static bool IsLockConflict(IOException exception) => (exception.HResult & 0xFFFF) is 11 or 13 or 35 or 32 or 33;

    // The process may not write the file: an access denial, or a read-only file system, which .NET reports as an
    // IOException with EROFS as the bare code or ERROR_WRITE_PROTECT in an HRESULT.
    internal static bool IsUnwritable(Exception exception) =>
        exception is UnauthorizedAccessException or IOException { HResult: 30 or unchecked((int)0x80070013) };
}

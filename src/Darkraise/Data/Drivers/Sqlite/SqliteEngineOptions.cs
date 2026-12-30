using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite;

// The engine's settings, taken from the open that builds the engine for a file; later opens share them.
[Experimental("DRDATA001")]
internal sealed record SqliteEngineOptions
{
    public int NewPageSize
    {
        get;
        init
        {
            if (value is < 512 or > 65536 || !int.IsPow2(value))
                throw new ArgumentOutOfRangeException(nameof(NewPageSize));
            field = value;
        }
    } = 4096;

    // How a rollback journal is finalized. Whether a database uses one or the write-ahead log is kept in its file and
    // changed by SqliteDatabase.SwitchToWalAsync and SwitchToRollbackAsync.
    public JournalMode JournalMode { get; init; } = JournalMode.Truncate;

    public int PageCachePages
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(PageCachePages));
            field = value;
        }
    } = 2_000;

    public long SubJournalMemoryBytes { get; init; } = 1 << 20;

    // The committed frames in the write-ahead log from which every commit checkpoints it.
    public int AutoCheckpointFrames
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(AutoCheckpointFrames));
            field = value;
        }
    } = 1_000;

    public TimeSpan BusyTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public bool ReadOnly { get; init; }

    public DatabaseLimits Limits { get; init; } = new();

    // For tests of the lock-byte page only; native SQLite always uses 0x40000000.
    public long LockOffset { get; init; } = StorageOptions.DefaultLockOffset;

    // Told what the engine works around without failing the call, such as a journal it could not delete after a commit.
    public Action<string>? Warning { get; init; }

    internal StorageOptions Storage =>
        new()
        {
            ReadOnly = ReadOnly,
            BusyTimeout = BusyTimeout,
            LockOffset = LockOffset,
        };

    internal PagerOptions Pager =>
        new()
        {
            PageCachePages = PageCachePages,
            Limits = Limits,
            LockOffset = LockOffset,
        };
}

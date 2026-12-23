using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// SQLite's lock bytes (lockingv3.html): the pending byte, the reserved byte and the 510-byte shared range, all held
// from open to close (D1, D3): exclusively from a read-write handle, so that native SQLite sees "database is locked",
// and from a read-only handle as the system gives it (shared under POSIX, exclusive on Windows).
[Experimental("DRDATA001")]
internal sealed class DatabaseLocks(SqliteFile file, long offset)
{
    private const long SharedSize = 510;

    // The waits of SQLite's default busy handler, in milliseconds; the last repeats.
    private static readonly int[] BusyDelays = [1, 2, 5, 10, 15, 20, 25, 25, 25, 50, 50, 100];

    private (long Offset, long Length)[] Ranges => [(offset, 1), (offset + 1, 1), (offset + 2, SharedSize)];

    // Takes every range, waiting while another process holds one, up to the busy timeout; an attempt that cannot take
    // them all releases the ones it took before it waits.
    public async ValueTask AcquireAsync(TimeSpan busyTimeout, CancellationToken cancellationToken)
    {
        if (file.FileSystem.LockScope == LockScope.None)
            return;
        long start = Stopwatch.GetTimestamp();
        for (int attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryTakeAll())
                return;
            TimeSpan left = busyTimeout - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero)
                throw StorageErrors.Busy();
            TimeSpan delay = TimeSpan.FromMilliseconds(BusyDelays[Math.Min(attempt, BusyDelays.Length - 1)]);
            await Task.Delay(delay < left ? delay : left, cancellationToken).ConfigureAwait(false);
        }
    }

    // D2: under POSIX any open of the file in this process drops its locks, so they are taken again before the engine
    // trusts the file. False when another process holds a range now.
    public bool Retake()
    {
        if (file.FileSystem.LockScope != LockScope.Process)
            return true;
        foreach ((long start, long length) in Ranges)
        {
            try
            {
                file.Lock(start, length);
            }
            catch (IOException e) when (SqliteFileSystem.IsLockConflict(e))
            {
                return false;
            }
        }
        return true;
    }

    private bool TryTakeAll()
    {
        var taken = new List<(long Offset, long Length)>(3);
        bool complete = false;
        try
        {
            foreach ((long start, long length) in Ranges)
            {
                try
                {
                    file.Lock(start, length);
                }
                catch (IOException e) when (SqliteFileSystem.IsLockConflict(e))
                {
                    return false;
                }
                taken.Add((start, length));
            }
            complete = true;
            return true;
        }
        finally
        {
            if (!complete)
            {
                foreach ((long start, long length) in taken)
                    file.Unlock(start, length);
            }
        }
    }
}

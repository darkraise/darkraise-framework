using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Storage;

// D1-D3 against the reference sqlite3 on the real file system, as the plan's lock table measured them: native SQLite is
// kept out while the engine has the file open, the engine waits while native SQLite holds it, and the platforms differ
// in who owns a lock.
[Trait("Category", ReferenceSqlite.Category)]
public sealed class NativeLockTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly StorageOptions Writable = new() { BusyTimeout = TimeSpan.FromMilliseconds(200) };
    private static readonly StorageOptions ReadOnly = Writable with { ReadOnly = true };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-storage-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public NativeLockTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "test.db");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_writable_open_keeps_native_readers_and_writers_out_until_it_closes()
    {
        Locking();
        ReferenceSqlite.Create(_path);

        await using (await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None))
        {
            Assert.True(ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").IsLocked);
            Assert.True(ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").IsLocked);
        }

        Assert.Equal(0, ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").ExitCode);
        Assert.Equal("2", ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").Output);
    }

    [Fact]
    public async Task A_writable_open_beside_a_native_reader_fails_as_busy_and_leaves_no_range_locked()
    {
        Locking();
        ReferenceSqlite.Create(_path);
        using ReferenceSqlite.Held reader = ReferenceSqlite.Hold(_path, "BEGIN; SELECT count(*) FROM t;");

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None)
        );

        Assert.True(error.IsTransient);
        // Another native process can still start a read (the pending byte is free) and take RESERVED.
        Assert.Equal("1", ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").Output);
        Assert.Equal(0, ReferenceSqlite.Run(_path, "BEGIN IMMEDIATE; ROLLBACK;").ExitCode);
    }

    [Fact]
    public async Task A_writable_open_beside_a_native_writer_fails_as_busy()
    {
        Locking();
        ReferenceSqlite.Create(_path);
        using ReferenceSqlite.Held writer = ReferenceSqlite.Hold(_path, "BEGIN IMMEDIATE; SELECT count(*) FROM t;");

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None)
        );

        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task A_busy_open_succeeds_once_the_native_transaction_ends()
    {
        Locking();
        ReferenceSqlite.Create(_path);
        ReferenceSqlite.Held reader = ReferenceSqlite.Hold(_path, "BEGIN; SELECT count(*) FROM t;");
        _ = Task.Delay(300).ContinueWith(_ => reader.Dispose(), TaskScheduler.Default);

        await using StorageLease lease = await DatabaseStorage.OpenAsync(
            OsFileSystem.Instance,
            _path,
            Writable with
            {
                BusyTimeout = TimeSpan.FromSeconds(30),
            },
            None
        );

        Assert.True(ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").IsLocked);
    }

    // Shared locks from a read-only handle under POSIX; an exclusive lock on Windows (measured).
    [Fact]
    public async Task A_read_only_open_beside_a_native_reader()
    {
        Locking();
        ReferenceSqlite.Create(_path);
        using ReferenceSqlite.Held reader = ReferenceSqlite.Hold(_path, "BEGIN; SELECT count(*) FROM t;");

        if (OsFileSystem.Instance.LockScope == LockScope.Handle)
        {
            DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, ReadOnly, None)
            );
            Assert.True(error.IsTransient);
            return;
        }

        await using StorageLease lease = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, ReadOnly, None);
        Assert.True(lease.IsReadOnly);
        Assert.Equal("1", ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").Output);
        Assert.True(ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").IsLocked);
    }

    [Fact]
    public async Task A_read_only_open_keeps_native_writers_out()
    {
        Locking();
        ReferenceSqlite.Create(_path);

        await using StorageLease lease = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, ReadOnly, None);

        Assert.True(ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").IsLocked);
    }

    // Under POSIX a File.Copy of the open file closes a second handle, which drops the locks: native SQLite gets in, and
    // the engine's next check finds the change counter moved and refuses everything until every connection closes.
    [Fact]
    public async Task On_posix_a_copy_of_the_open_file_drops_the_locks_and_the_next_check_finds_out()
    {
        Locking();
        Assert.SkipUnless(OsFileSystem.Instance.LockScope == LockScope.Process, "POSIX record locks only");
        ReferenceSqlite.Create(_path);
        StorageLease lease = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None);
        await lease.Storage.EnsureLocksAsync(None);

        File.Copy(_path, _path + ".copy");
        Assert.Equal(0, ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").ExitCode);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await lease.Storage.EnsureLocksAsync(None)
        );
        Assert.False(error.IsTransient);
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await lease.Storage.EnsureLocksAsync(None));
        await lease.DisposeAsync();
        await using StorageLease reopened = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None);
        await reopened.Storage.EnsureLocksAsync(None);
    }

    [Fact]
    public async Task On_posix_the_locks_a_copy_dropped_are_taken_again_at_the_next_check()
    {
        Locking();
        Assert.SkipUnless(OsFileSystem.Instance.LockScope == LockScope.Process, "POSIX record locks only");
        ReferenceSqlite.Create(_path);
        await using StorageLease lease = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None);

        File.Copy(_path, _path + ".copy");
        await lease.Storage.EnsureLocksAsync(None);

        Assert.True(ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").IsLocked);
    }

    [Fact]
    public async Task On_windows_a_copy_of_the_open_file_keeps_the_locks()
    {
        Locking();
        Assert.SkipUnless(OsFileSystem.Instance.LockScope == LockScope.Handle, "per-handle locks only");
        ReferenceSqlite.Create(_path);
        await using StorageLease lease = await DatabaseStorage.OpenAsync(OsFileSystem.Instance, _path, Writable, None);

        File.Copy(_path, _path + ".copy");

        Assert.True(ReferenceSqlite.Run(_path, "INSERT INTO t VALUES (2);").IsLocked);
        await lease.Storage.EnsureLocksAsync(None);
    }

    private static void Locking() =>
        Assert.SkipWhen(OsFileSystem.Instance.LockScope == LockScope.None, "no byte-range locks on this system (D4)");
}

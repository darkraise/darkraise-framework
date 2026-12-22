using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Storage;

// D1-D3 on the in-memory file system, under both lock scopes: the lock bytes, the registry, read-only opens and the
// lost-lock check.
public sealed class DatabaseStorageTests
{
    private const long Pending = StorageOptions.DefaultLockOffset;
    private const long Reserved = Pending + 1;
    private const long Shared = Pending + 2;

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly StorageOptions Writable = new() { BusyTimeout = TimeSpan.FromMilliseconds(50) };
    private static readonly StorageOptions ReadOnly = Writable with { ReadOnly = true };

    public static TheoryData<bool> Scopes => new(true, false);

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task A_writable_open_holds_every_lock_byte_until_the_last_close(bool perProcess)
    {
        FaultFileSystem fs = Database(Scope(perProcess));

        await using (StorageLease first = await DatabaseStorage.OpenAsync(fs, "db", Writable, None))
        await using (StorageLease second = await DatabaseStorage.OpenAsync(fs, "db", Writable, None))
        {
            Assert.Same(first.Storage, second.Storage);
            Assert.False(first.IsReadOnly);
            foreach ((long offset, long length) in Ranges)
                Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", offset, length, shared: true));
            await first.DisposeAsync();
            Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", Shared, 510, shared: true));
        }

        foreach ((long offset, long length) in Ranges)
            fs.HoldExternalLock("db", offset, length, shared: false).Dispose();
    }

    [Fact]
    public async Task The_lock_offset_moves_the_lock_bytes()
    {
        FaultFileSystem fs = Database(LockScope.Handle);

        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable with { LockOffset = 4096 }, None);

        fs.HoldExternalLock("db", Pending, 512, shared: false).Dispose();
        Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", 4096 + 2, 510, shared: true));
    }

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task An_open_beside_a_native_reader_fails_as_busy_and_leaves_no_range_locked(bool perProcess)
    {
        FaultFileSystem fs = Database(Scope(perProcess));
        using IDisposable reader = fs.HoldExternalLock("db", Shared, 510, shared: true);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", Writable, None)
        );

        Assert.True(error.IsTransient);
        fs.HoldExternalLock("db", Pending, 1, shared: false).Dispose();
        fs.HoldExternalLock("db", Reserved, 1, shared: false).Dispose();
    }

    [Fact]
    public async Task A_busy_open_waits_for_the_native_lock_to_go()
    {
        FaultFileSystem fs = Database(LockScope.Handle);
        IDisposable writer = fs.HoldExternalLock("db", Reserved, 1, shared: false);
        _ = Task.Delay(100).ContinueWith(_ => writer.Dispose(), TaskScheduler.Default);

        await using StorageLease lease = await DatabaseStorage.OpenAsync(
            fs,
            "db",
            Writable with
            {
                BusyTimeout = TimeSpan.FromSeconds(30),
            },
            None
        );

        Assert.False(lease.IsReadOnly);
    }

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Concurrent_opens_of_one_path_share_one_storage(bool perProcess)
    {
        FaultFileSystem fs = Database(Scope(perProcess));

        StorageLease[] leases = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => DatabaseStorage.OpenAsync(fs, "db", Writable, None).AsTask())
        );

        Assert.Single(leases.Select(lease => lease.Storage).Distinct());
        foreach (StorageLease lease in leases)
            await lease.DisposeAsync();
        fs.HoldExternalLock("db", Shared, 510, shared: false).Dispose();
    }

    [Fact]
    public async Task Each_file_system_has_its_own_storage_for_a_path()
    {
        await using StorageLease one = await DatabaseStorage.OpenAsync(Database(LockScope.Handle), "db", Writable, None);
        await using StorageLease two = await DatabaseStorage.OpenAsync(Database(LockScope.Handle), "db", Writable, None);

        Assert.NotSame(one.Storage, two.Storage);
    }

    [Fact]
    public async Task A_writable_open_creates_a_missing_file_and_a_read_only_open_refuses_one()
    {
        var fs = new FaultFileSystem();

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None)
        );
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        Assert.False(error.IsTransient);
        Assert.Equal([], fs.ReadFile("db")!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_only_open_shares_with_native_readers_only_where_its_locks_are_shared(bool shared)
    {
        FaultFileSystem fs = Database(Scope(perProcess: shared));

        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None);

        Assert.True(lease.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", Reserved, 1, shared: false));
        if (shared)
            fs.HoldExternalLock("db", Shared, 510, shared: true).Dispose();
        else
            Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", Shared, 510, shared: true));
    }

    [Fact]
    public async Task A_read_only_open_joins_a_writable_storage_read_only()
    {
        FaultFileSystem fs = Database(LockScope.Process);
        await using StorageLease writable = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        await using StorageLease readOnly = await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None);

        Assert.Same(writable.Storage, readOnly.Storage);
        Assert.True(readOnly.IsReadOnly);
        Assert.False(writable.IsReadOnly);
    }

    [Fact]
    public async Task An_open_while_the_last_lease_closes_its_engine_waits_and_gets_a_new_storage()
    {
        FaultFileSystem fs = Database(LockScope.Process);
        StorageLease last = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);
        var engine = new SlowEngine();
        await last.Storage.GetEngineAsync(_ => new ValueTask<SlowEngine>(engine), None);

        Task close = last.DisposeAsync().AsTask();
        Task<StorageLease> open = DatabaseStorage.OpenAsync(fs, "db", Writable, None).AsTask();
        await Task.Delay(20);
        Assert.False(close.IsCompleted);
        Assert.False(open.IsCompleted);

        engine.Closed.SetResult();
        await close;
        await using StorageLease reopened = await open;
        Assert.NotSame(last.Storage, reopened.Storage);
    }

    private sealed class SlowEngine : IAsyncDisposable
    {
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask DisposeAsync() => new(Closed.Task);
    }

    [Fact]
    public async Task A_writable_open_is_refused_while_the_path_is_open_read_only_here()
    {
        FaultFileSystem fs = Database(LockScope.Process);
        StorageLease readOnly = await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", Writable, None)
        );
        await readOnly.DisposeAsync();
        await using StorageLease writable = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        Assert.False(error.IsTransient);
        Assert.Contains("read-only in this process", error.Message, StringComparison.Ordinal);
        Assert.False(writable.IsReadOnly);
    }

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task The_checks_pass_while_nothing_else_touched_the_file(bool perProcess)
    {
        FaultFileSystem fs = Database(Scope(perProcess));
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        await lease.Storage.EnsureLocksAsync(None);
        await lease.Storage.EnsureLocksAsync(None);
    }

    // Under POSIX closing another handle on the file drops the locks, as a File.Copy does; another process then writes.
    [Fact]
    public async Task A_change_made_after_the_locks_dropped_marks_the_storage_failed_until_every_lease_closes()
    {
        FaultFileSystem fs = Database(LockScope.Process);
        StorageLease first = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);
        StorageLease second = await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None);
        await WriteChangeCounterAsync(fs, 2);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await first.Storage.EnsureLocksAsync(None)
        );
        DatabaseConnectionException again = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await second.Storage.EnsureLocksAsync(None)
        );
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", Writable, None)
        );

        Assert.False(error.IsTransient);
        Assert.Contains("changed by another process", error.Message, StringComparison.Ordinal);
        Assert.Equal(error.Message, again.Message);
        await first.DisposeAsync();
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", ReadOnly, None)
        );
        await second.DisposeAsync();
        await using StorageLease reopened = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);
        await reopened.Storage.EnsureLocksAsync(None);
    }

    [Fact]
    public async Task A_lock_another_process_took_after_the_drop_marks_the_storage_lost()
    {
        FaultFileSystem fs = Database(LockScope.Process);
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);
        fs.DropLocks("db");
        using IDisposable reader = fs.HoldExternalLock("db", Shared, 510, shared: true);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await lease.Storage.EnsureLocksAsync(None)
        );

        Assert.False(error.IsTransient);
        Assert.Contains("locks were lost", error.Message, StringComparison.Ordinal);
    }

    // On Windows the locks belong to the handle: another handle opened and closed drops nothing.
    [Fact]
    public async Task Per_handle_locks_survive_another_handle_closing()
    {
        FaultFileSystem fs = Database(LockScope.Handle);
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        (await fs.OpenAsync("db", SqliteOpenMode.ReadOnly, None)).Dispose();

        Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", Shared, 510, shared: true));
        await lease.Storage.EnsureLocksAsync(None);
    }

    [Fact]
    public async Task A_sharing_violation_at_open_is_retried_then_reported_as_busy()
    {
        var fs = new FaultFileSystem(LockScope.Handle, retriesTransientErrors: true);
        fs.AddFile("db", Header(1));
        fs.Fail(0, FaultKind.SharingViolation, SqliteFileSystem.TransientRetries + 1);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", Writable, None)
        );
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task An_io_error_at_open_is_not_transient_and_registers_nothing()
    {
        FaultFileSystem fs = Database(LockScope.Handle);
        fs.Fail(1, FaultKind.IoError);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await DatabaseStorage.OpenAsync(fs, "db", Writable, None)
        );
        await using StorageLease lease = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        Assert.False(error.IsTransient);
        Assert.IsType<IOException>(error.InnerException);
    }

    private static (long Offset, long Length)[] Ranges => [(Pending, 1), (Reserved, 1), (Shared, 510)];

    private static LockScope Scope(bool perProcess) => perProcess ? LockScope.Process : LockScope.Handle;

    private static FaultFileSystem Database(LockScope scope)
    {
        var fs = new FaultFileSystem(scope);
        fs.AddFile("db", Header(1));
        return fs;
    }

    private static byte[] Header(uint changeCounter)
    {
        byte[] header = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(24), changeCounter);
        return header;
    }

    private static async Task WriteChangeCounterAsync(FaultFileSystem fs, uint value)
    {
        using SqliteFile other = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None);
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        await other.WriteAsync(24, bytes, None);
    }

    // D3: the first open finds that the process cannot write the file; a later writable open gets what there is.
    [Theory]
    [InlineData((int)FaultKind.AccessDenied)]
    [InlineData((int)FaultKind.ReadOnlyFileSystem)]
    public async Task A_file_the_process_cannot_write_opens_read_only_and_later_opens_join_it(int refusal)
    {
        FaultFileSystem fs = Database(LockScope.Handle);
        fs.Fail(fs.Operations, (FaultKind)refusal);

        await using StorageLease first = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);
        await using StorageLease second = await DatabaseStorage.OpenAsync(fs, "db", Writable, None);

        Assert.True(first.IsReadOnly);
        Assert.True(second.IsReadOnly);
        Assert.Same(first.Storage, second.Storage);
    }
}

using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Storage;

// D12: the in-memory file system's operations, crash images, injected faults and lock model.
public sealed class FaultFileSystemTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task A_read_past_the_end_is_short_and_a_write_past_it_zero_fills()
    {
        var fs = new FaultFileSystem();
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);

        await file.WriteAsync(4, new byte[] { 9, 9 }, None);
        byte[] buffer = new byte[10];

        Assert.Equal(6, await file.ReadAsync(0, buffer, None));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 9, 9, 0, 0, 0, 0 }, buffer);
        await file.TruncateAsync(5, None);
        Assert.Equal(5, await file.GetLengthAsync(None));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 9 }, fs.ReadFile("db"));
    }

    [Theory]
    [InlineData((int)LossPattern.KeepUnsynced)]
    [InlineData((int)LossPattern.DropUnsynced)]
    [InlineData((int)LossPattern.Seeded)]
    [InlineData((int)LossPattern.DirectoryLoss)]
    public async Task What_a_sync_covered_survives_every_pattern(int patternValue)
    {
        var pattern = (LossPattern)patternValue;
        var fs = new FaultFileSystem();
        fs.AddFile("db", [1, 1, 1, 1]);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None);
        await file.WriteAsync(0, new byte[] { 2, 2 }, None);
        await file.SyncAsync(None);
        int inFlight = fs.Operations;
        await file.WriteAsync(2, new byte[] { 3, 3 }, None);

        FaultFileSystem crashed = fs.Crash(fs.Operations, pattern, seed: 7, inFlight);

        byte[] after = crashed.ReadFile("db")!;
        Assert.Equal(new byte[] { 2, 2 }, after[..2]);
        if (pattern == LossPattern.KeepUnsynced)
            Assert.Equal(new byte[] { 2, 2, 3, 3 }, after);
        if (pattern == LossPattern.DropUnsynced)
            Assert.Equal(new byte[] { 2, 2, 1, 1 }, after);
    }

    [Fact]
    public async Task A_crash_keeps_nothing_from_the_crash_operation_on()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", [1]);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None);
        int write = fs.Operations;
        await file.WriteAsync(0, new byte[] { 2 }, None);
        await file.SyncAsync(None);

        Assert.Equal(new byte[] { 1 }, fs.Crash(write, LossPattern.KeepUnsynced, 0, 0).ReadFile("db"));
        Assert.Equal(new byte[] { 2 }, fs.Crash(fs.Operations, LossPattern.DropUnsynced, 0, 0).ReadFile("db"));
    }

    [Fact]
    public async Task A_seeded_crash_is_reproducible_and_tears_writes_only_at_sector_boundaries()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", new byte[4096]);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None);
        byte[] page = Enumerable.Repeat((byte)0xAB, 2048).ToArray();
        await file.WriteAsync(256, page, None);

        var seen = new HashSet<string>();
        for (int seed = 0; seed < 64; seed++)
        {
            byte[] after = fs.Crash(fs.Operations, LossPattern.Seeded, seed, 0).ReadFile("db")!;
            Assert.Equal(after, fs.Crash(fs.Operations, LossPattern.Seeded, seed, 0).ReadFile("db"));
            // Sectors of 512 bytes counted from the start of the file: the first and last are partly covered.
            for (int sector = 0; sector < 4096; sector += 512)
            {
                byte[] bytes = after[sector..(sector + 512)];
                byte[] written = new byte[512];
                for (int i = 0; i < 512; i++)
                    written[i] = sector + i >= 256 && sector + i < 256 + 2048 ? (byte)0xAB : (byte)0;
                Assert.True(
                    bytes.SequenceEqual(written) || bytes.All(b => b == 0),
                    $"seed {seed} sector {sector} is torn inside"
                );
            }
            seen.Add(Convert.ToHexString(after));
        }
        Assert.True(seen.Count > 2, "the seeds give more than kept and dropped");
    }

    [Fact]
    public async Task Directory_loss_undoes_a_create_of_the_transaction_in_flight_even_after_its_sync()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", [1]);
        int inFlight = fs.Operations;
        using (SqliteFile journal = await fs.OpenAsync("db-journal", SqliteOpenMode.ReadWriteCreate, None))
        {
            await journal.WriteAsync(0, new byte[] { 5 }, None);
            await journal.SyncAsync(None);
        }

        Assert.Null(fs.Crash(fs.Operations, LossPattern.DirectoryLoss, 1, inFlight).ReadFile("db-journal"));
        Assert.Equal(new byte[] { 5 }, fs.Crash(fs.Operations, LossPattern.DropUnsynced, 1, inFlight).ReadFile("db-journal"));
        Assert.Equal(
            new byte[] { 5 },
            fs.Crash(fs.Operations, LossPattern.DirectoryLoss, 1, fs.Operations).ReadFile("db-journal")
        );
    }

    [Fact]
    public async Task Directory_loss_brings_back_a_file_deleted_in_flight_with_its_last_synced_content()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db-journal", [1]);
        using (SqliteFile journal = await fs.OpenAsync("db-journal", SqliteOpenMode.ReadWrite, None))
        {
            await journal.WriteAsync(0, new byte[] { 2 }, None);
            await journal.SyncAsync(None);
            await journal.WriteAsync(0, new byte[] { 3 }, None);
        }
        int inFlight = fs.Operations;
        await fs.DeleteAsync("db-journal", None);

        Assert.Equal(new byte[] { 2 }, fs.Crash(fs.Operations, LossPattern.DirectoryLoss, 3, inFlight).ReadFile("db-journal"));
        Assert.Null(fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 3, inFlight).ReadFile("db-journal"));
    }

    [Fact]
    public async Task Creates_and_deletes_before_the_transaction_in_flight_are_kept_unsynced()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("old", [1]);
        (await fs.OpenAsync("new", SqliteOpenMode.ReadWriteCreate, None)).Dispose();
        await fs.DeleteAsync("old", None);

        FaultFileSystem crashed = fs.Crash(fs.Operations, LossPattern.DirectoryLoss, 0, fs.Operations);

        Assert.Equal([], crashed.ReadFile("new")!);
        Assert.Null(crashed.ReadFile("old"));
    }

    [Theory]
    [InlineData((int)FaultKind.IoError, unchecked((int)0x80131620))]
    [InlineData((int)FaultKind.DiskFull, unchecked((int)0x80070070))]
    public async Task A_fault_fails_its_operation_only(int kindValue, int hresult)
    {
        var kind = (FaultKind)kindValue;
        var fs = new FaultFileSystem();
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);
        fs.Fail(fs.Operations + 1, kind);

        await file.WriteAsync(0, new byte[] { 1 }, None);
        IOException error = await Assert.ThrowsAsync<IOException>(async () => await file.ReadAsync(0, new byte[1], None));
        await file.SyncAsync(None);

        Assert.Equal(hresult, error.HResult);
        Assert.Equal(new byte[] { 1 }, fs.ReadFile("db"));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(SqliteFileSystem.TransientRetries, true)]
    [InlineData(SqliteFileSystem.TransientRetries + 1, false)]
    public async Task Sharing_violations_are_retried_ten_times_with_growing_waits(int violations, bool opens)
    {
        var fs = new FaultFileSystem(retriesTransientErrors: true);
        fs.Fail(0, FaultKind.SharingViolation, violations);

        if (opens)
        {
            (await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None)).Dispose();
            Assert.Equal(Enumerable.Range(1, violations).Select(n => TimeSpan.FromMilliseconds(25 * n)), fs.RetryDelays);
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(async () => await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None));
            Assert.Equal(SqliteFileSystem.TransientRetries, fs.RetryDelays.Count);
        }
    }

    [Fact]
    public async Task Without_retries_a_sharing_violation_fails_at_once()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", [1]);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None);
        fs.Fail(fs.Operations, FaultKind.SharingViolation);

        await Assert.ThrowsAsync<IOException>(async () => await file.TruncateAsync(0, None));
        Assert.Empty(fs.RetryDelays);
    }

    [Fact]
    public async Task A_cancellation_lands_at_its_operation()
    {
        var fs = new FaultFileSystem();
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);
        using var source = new CancellationTokenSource();
        fs.CancelAt(fs.Operations + 1, source);

        await file.WriteAsync(0, new byte[] { 1 }, source.Token);
        Assert.False(source.IsCancellationRequested);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await file.WriteAsync(1, new byte[] { 2 }, source.Token)
        );
        Assert.Equal(new byte[] { 1 }, fs.ReadFile("db"));
    }

    [Fact]
    public async Task Per_handle_locks_refuse_a_range_the_handle_holds_and_another_handle()
    {
        var fs = new FaultFileSystem(LockScope.Handle);
        using SqliteFile first = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);
        first.Lock(10, 5);

        Assert.Throws<IOException>(() => first.Lock(12, 1));
        using (SqliteFile second = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
            Assert.Throws<IOException>(() => second.Lock(10, 1));
        first.Lock(20, 1);
        Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", 10, 1, shared: true));
        first.Dispose();
        fs.HoldExternalLock("db", 10, 1, shared: false).Dispose();
    }

    [Fact]
    public async Task Per_process_locks_are_shared_by_the_handles_and_dropped_by_any_close()
    {
        var fs = new FaultFileSystem(LockScope.Process);
        using SqliteFile first = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);
        first.Lock(10, 5);
        first.Lock(10, 5);

        using (SqliteFile second = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
        {
            second.Lock(10, 1);
            Assert.Throws<InvalidOperationException>(() => fs.HoldExternalLock("db", 10, 1, shared: true));
        }
        fs.HoldExternalLock("db", 10, 5, shared: false).Dispose();
    }

    [Fact]
    public async Task A_read_only_handle_takes_shared_locks_per_process_and_exclusive_ones_per_handle()
    {
        var process = new FaultFileSystem(LockScope.Process);
        process.AddFile("db", [1]);
        using SqliteFile shared = await process.OpenAsync("db", SqliteOpenMode.ReadOnly, None);
        shared.Lock(10, 5);
        process.HoldExternalLock("db", 10, 5, shared: true).Dispose();
        Assert.Throws<InvalidOperationException>(() => process.HoldExternalLock("db", 10, 5, shared: false));

        var handle = new FaultFileSystem(LockScope.Handle);
        handle.AddFile("db", [1]);
        using SqliteFile exclusive = await handle.OpenAsync("db", SqliteOpenMode.ReadOnly, None);
        exclusive.Lock(10, 5);
        Assert.Throws<InvalidOperationException>(() => handle.HoldExternalLock("db", 10, 5, shared: true));
    }

    [Fact]
    public async Task An_external_lock_refuses_ours_until_released()
    {
        var fs = new FaultFileSystem(LockScope.Process);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadWriteCreate, None);
        IDisposable native = fs.HoldExternalLock("db", 10, 5, shared: true);

        IOException error = Assert.Throws<IOException>(() => file.Lock(12, 1));
        Assert.True(SqliteFileSystem.IsLockConflict(error));
        native.Dispose();
        file.Lock(12, 1);
    }
}

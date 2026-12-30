using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D7's checkpoints: explicit, automatic and at the last close, their order on the disk, and D13's failures in them.
public sealed class CheckpointTests
{
    private static SqliteEngineOptions Automatic(List<string>? warnings = null) =>
        Options() with
        {
            AutoCheckpointFrames = 4,
            Warning = warnings is null ? null : warnings.Add,
        };

    [Fact]
    public async Task A_checkpoint_syncs_the_log_copies_each_page_once_in_order_and_syncs_the_database()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (5, 0x51), (2, 0x21));
        await CommitAsync(db, (2, 0x22));
        int start = fs.Operations;

        Assert.Equal(new CheckpointResult(3, 3, null), await db.CheckpointAsync(None));

        Assert.Equal(["Sync db-wal", "Write db @4096+4096", "Write db @16384+4096", "Sync db"], TraceFrom(fs, start));
        Assert.Equal((0x22, 0x51), (Mark(fs.ReadFile("db")!, PageSize, 2), Mark(fs.ReadFile("db")!, PageSize, 5)));
        start = fs.Operations;
        Assert.Equal(new CheckpointResult(3, 3, null), await db.CheckpointAsync(None));
        Assert.Empty(TraceFrom(fs, start));
    }

    [Fact]
    public async Task A_checkpoint_of_a_smaller_database_cuts_the_file_and_skips_the_dropped_pages()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (8, 0x88));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await tx.SetPageCountAsync(5, None);
            await tx.CommitAsync(None);
        }
        int start = fs.Operations;

        await db.CheckpointAsync(None);

        Assert.Equal(["Sync db-wal", "Write db @0+4096", "Truncate db 20480", "Sync db"], TraceFrom(fs, start));
    }

    [Fact]
    public async Task In_rollback_mode_a_checkpoint_does_nothing_and_a_read_only_connection_refuses_one()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using SqliteDatabase readOnly = await OpenAsync(fs, Options() with { ReadOnly = true });

        Assert.Equal(default, await db.CheckpointAsync(None));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await readOnly.CheckpointAsync(None));
        Assert.Empty(fs.Trace);
    }

    [Fact]
    public async Task A_commit_that_brings_the_log_to_its_threshold_checkpoints_it_and_the_next_one_restarts_it()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Automatic());
        await CommitAsync(db, (2, 1), (3, 1));
        Assert.Equal(0u, db.Engine.Log!.CopiedFrames);

        await CommitAsync(db, (2, 2), (3, 2));

        Assert.Equal((4u, 4u), (db.Engine.Log.Frames, db.Engine.Log.CopiedFrames));
        Assert.Equal(2, Mark(fs.ReadFile("db")!, PageSize, 2));
        long length = fs.ReadFile("db-wal")!.Length;
        await CommitAsync(db, (2, 3));
        Assert.Equal((1u, 0u), (db.Engine.Log.Frames, db.Engine.Log.CopiedFrames));
        Assert.Equal(length, fs.ReadFile("db-wal")!.Length);
        Assert.Equal((1u, 9u), ((await ScanAsync(fs)).Mark, (await ScanAsync(fs)).PageCount));
    }

    [Fact]
    public async Task An_error_at_any_operation_of_an_automatic_checkpoint_leaves_the_commit_reported()
    {
        (int first, int end) = await AutomaticAsync(null);
        Assert.True(end - first >= 6);

        for (int at = first; at < end; at++)
            await AutomaticAsync(at);
    }

    // The fourth frame's commit, then its automatic checkpoint, which an I/O error interrupts at failAt. Returns the
    // checkpoint's operations.
    private static async Task<(int First, int End)> AutomaticAsync(int? failAt)
    {
        var warnings = new List<string>();
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Automatic(warnings));
        await CommitAsync(db, (2, 1), (3, 1));
        int start = fs.Operations;
        if (failAt is { } at)
            fs.Fail(at, FaultKind.IoError);

        await CommitAsync(db, (2, 2), (4, 2));

        int end = fs.Operations;
        if (failAt is null)
        {
            Assert.Empty(warnings);
            // The commit's sync of the log ends it; the checkpoint begins with D2's look at the log's path.
            return (fs.Trace.First(op => op.Index >= start && op.Kind == FileOperationKind.Sync).Index + 1, end);
        }
        Assert.Single(warnings);
        Assert.Equal(0u, db.Engine.Log!.CopiedFrames);
        byte[] image = await ImageAsync(db);
        Assert.Equal((2, 1, 2), (Mark(image, PageSize, 2), Mark(image, PageSize, 3), Mark(image, PageSize, 4)));
        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(end, LossPattern.DropUnsynced, 0, end)));

        CheckpointResult result = await db.CheckpointAsync(None);
        Assert.Equal((4u, 4u), (result.LogFrames, result.CopiedFrames));
        Assert.IsType<DatabaseConnectionException>(result.EarlierFailure);
        Assert.Null((await db.CheckpointAsync(None)).EarlierFailure);
        Assert.Equal(image, fs.ReadFile("db"));
        return (0, end);
    }

    [Fact]
    public async Task An_error_at_any_operation_of_an_explicit_checkpoint_fails_it_and_the_next_one_starts_over()
    {
        int operations = 0;
        for (int offset = 0; offset == 0 || offset < operations; offset++)
        {
            FaultFileSystem fs = Fixture();
            await using SqliteDatabase db = await OpenWalAsync(fs);
            await CommitAsync(db, (2, 0x22), (3, 0x33));
            byte[] image = await ImageAsync(db);
            int start = fs.Operations;
            fs.Fail(start + offset, FaultKind.DiskFull);

            var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.CheckpointAsync(None));

            Assert.False(failed.IsTransient);
            Assert.False(failed.OutcomeUnknown);
            Assert.Equal(image, await ImageAsync(db));
            Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.Seeded, offset, fs.Operations)));
            start = fs.Operations;
            Assert.Equal(new CheckpointResult(2, 2, null), await db.CheckpointAsync(None));
            operations = fs.Operations - start;
            Assert.Equal(image, fs.ReadFile("db"));
        }
        Assert.True(operations >= 6);
    }

    [Fact]
    public async Task Cancellation_stops_a_checkpoint_before_its_first_write_only()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22), (3, 0x33));
        using var before = new CancellationTokenSource();
        await before.CancelAsync();
        int start = fs.Operations;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await db.CheckpointAsync(before.Token));
        Assert.Empty(TraceFrom(fs, start));

        using var during = new CancellationTokenSource();
        var probe = fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations);
        await using (SqliteDatabase dry = await OpenAsync(probe))
        {
            int first = probe.Operations;
            await dry.CheckpointAsync(None);
            int write = probe.Trace.First(op => op.Index >= first && op.Kind == FileOperationKind.Write).Index;
            fs.CancelAt(fs.Operations + write - first, during);
        }
        Assert.Equal(new CheckpointResult(2, 2, null), await db.CheckpointAsync(during.Token));
        Assert.True(during.IsCancellationRequested);
    }

    [Fact]
    public async Task The_last_close_checkpoints_the_log_and_cuts_it_to_nothing()
    {
        FaultFileSystem fs = Fixture();
        SqliteDatabase db = await OpenWalAsync(fs);
        SqliteDatabase other = await OpenAsync(fs);
        await CommitAsync(db, (2, 0x22));
        byte[] image = await ImageAsync(db);
        int start = fs.Operations;
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(fs, start));

        await other.DisposeAsync();

        Assert.Equal(["Sync db-wal", "Write db @4096+4096", "Sync db", "Truncate db-wal 0", "Sync db-wal"], TraceFrom(fs, start));
        Assert.Equal(image, fs.ReadFile("db"));
        start = fs.Operations;
        await using (await OpenAsync(fs)) { }
        Assert.Empty(TraceFrom(fs, start));
    }

    [Theory]
    [MemberData(nameof(Patterns), MemberType = typeof(Logs))]
    public async Task A_crash_or_an_error_at_any_operation_of_the_last_close_keeps_every_commit(int pattern)
    {
        FaultFileSystem fs = Fixture();
        SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22), (3, 0x33));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, await tx.AllocatePageAsync(None), 0x10);
            await MarkAsync(tx, 2, 0x23);
            await tx.CommitAsync(None);
        }
        byte[] image = await ImageAsync(db);
        int start = fs.Operations;
        await db.DisposeAsync();
        for (int at = start; at <= fs.Operations; at++)
            Assert.Equal(image, await ReopenedImageAsync(fs.Crash(at, (LossPattern)pattern, seed: at, inFlightFrom: start)));

        for (int at = 0; at < fs.Operations - start; at++)
        {
            var warnings = new List<string>();
            FaultFileSystem crashed = fs.Crash(start, LossPattern.KeepUnsynced, 0, start);
            SqliteDatabase again = await OpenAsync(crashed, Options() with { Warning = warnings.Add });
            crashed.Fail(crashed.Operations + at, FaultKind.IoError);
            await again.DisposeAsync();
            Assert.Single(warnings);
            Assert.Equal(image, await ReopenedImageAsync(crashed));
        }
    }

    [Fact]
    public async Task A_close_while_a_transaction_was_left_open_keeps_what_it_needs_in_the_log()
    {
        FaultFileSystem fs = Fixture();
        SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x21));
        ReadTransaction leaked = await db.BeginReadAsync(None);
        await CommitAsync(db, (2, 0x22));
        byte[] image = await ImageAsync(db);

        await db.DisposeAsync();

        Assert.NotEmpty(fs.ReadFile("db-wal")!);
        Assert.Equal(0x21, Mark(fs.ReadFile("db")!, PageSize, 2));
        Assert.Equal(image, await ReopenedImageAsync(fs));
        GC.KeepAlive(leaked);
    }
}

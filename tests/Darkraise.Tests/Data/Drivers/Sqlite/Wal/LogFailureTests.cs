using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D13 and D2 in WAL mode: a failure before the commit frame's write rolls the transaction back, one from it on leaves
// the outcome unknown; a log another process changed marks the engine lost.
public sealed class LogFailureTests
{
    private static readonly string[] Changes = ["delete", "truncate", "append", "restart", "replace"];

    public static TheoryData<string, bool> LostCases()
    {
        var data = new TheoryData<string, bool>();
        foreach (string change in Changes)
        {
            data.Add(change, true);
            data.Add(change, false);
        }
        return data;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_error_at_each_operation_of_a_commit_rolls_back_before_its_commit_frame_and_is_unknown_from_it(
        bool restarts
    )
    {
        (FaultFileSystem dry, SqliteDatabase clean, WriteTransaction done) = await PrepareAsync(restarts);
        int start = dry.Operations;
        await done.CommitAsync(None);
        int end = dry.Operations;
        var writes = dry.Trace.Where(op => op.Index >= start && op.Kind == FileOperationKind.Write).ToList();
        Assert.Equal(restarts ? 3 : 2, writes.Count);
        int commitFrame = writes[^1].Index;
        await done.DisposeAsync();
        await clean.DisposeAsync();

        for (int at = start; at < end; at++)
        {
            (FaultFileSystem fs, SqliteDatabase db, WriteTransaction tx) = await PrepareAsync(restarts);
            byte[] before = await ImageAsync(db);
            // Reading the image is no part of the dry run: number the operation from here.
            fs.Fail(fs.Operations + at - start, FaultKind.IoError);

            var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));

            await tx.DisposeAsync();
            Assert.False(failed.IsTransient);
            Assert.Equal(at >= commitFrame, failed.OutcomeUnknown);
            if (at < commitFrame)
            {
                Assert.Equal(before, await ImageAsync(db));
                await CommitAsync(db, (4, 0x44));
                byte[] next = await ImageAsync(db);
                Assert.Equal((0x44, 0), (Mark(next, PageSize, 4), next.Length - before.Length));
                await db.DisposeAsync();
                Assert.Equal(next, await ReopenedImageAsync(fs));
                continue;
            }
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
            int refusing = fs.Operations;
            await db.DisposeAsync();
            Assert.Empty(TraceFrom(fs, refusing));
            byte[] image = await ReopenedImageAsync(fs);
            Assert.True(
                image.AsSpan().SequenceEqual(before)
                    || (Mark(image, PageSize, 2), Mark(image, PageSize, 3)) == ((byte)0x22, (byte)0x33),
                $"operation {at}"
            );
        }
    }

    [Fact]
    public async Task A_failed_spill_forgets_the_transaction_s_frames_and_leaves_it_rollback_only()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        await CommitAsync(db, (2, 0x02));
        byte[] before = await ImageAsync(db);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 2; page <= 6; page++)
                await MarkAsync(tx, page, 0xEE);
            await tx.GetWritablePageAsync(7, None);
            // D2's look at the log takes four operations: an open, a length, the header and the frame behind the last commit.
            fs.Fail(fs.Operations + 4, FaultKind.DiskFull);

            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.SpillIfNeededAsync(None));

            Assert.True(tx.IsRollbackOnly);
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));
            await tx.RollbackAsync(None);
        }
        Assert.Equal(before, await ImageAsync(db));
        await CommitAsync(db, (3, 0x33));
        Assert.Equal(2u, db.Engine.Log!.Frames);
        byte[] after = await ImageAsync(db);
        Assert.Equal(after, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations)));
    }

    [Theory]
    [MemberData(nameof(LostCases))]
    public async Task A_log_changed_by_another_process_between_transactions_marks_the_engine_lost(string change, bool read)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22));
        await ChangeLogAsync(fs, change);
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            if (read)
                (await db.BeginReadAsync(None)).Dispose();
            else
                await (await db.BeginWriteAsync(None)).DisposeAsync();
        });

        Assert.False(lost.IsTransient);
        Assert.Contains("write-ahead log", lost.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.CheckpointAsync(None));
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(fs, start));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_log_changed_while_a_transaction_has_spilled_fails_its_commit_and_nothing_more_is_written(bool delete)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 5; page++)
            await MarkAsync(tx, page, 0xEE);
        await ChangeLogAsync(fs, delete ? "delete" : "truncate");
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));

        Assert.False(lost.OutcomeUnknown);
        await tx.RollbackAsync(None);
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(fs, start));
    }

    [Fact]
    public async Task Locks_another_process_took_after_they_were_dropped_fail_the_next_transaction()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x22));
        using (ReadTransaction again = await db.BeginReadAsync(None)) { }
        fs.DropLocks("db");
        using IDisposable native = fs.HoldExternalLock("db", 0x40000002, 510, shared: true);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
    }

    // Frames of pages 2 and 3 after one commit; with restarts, after a full checkpoint, so the commit starts a new run.
    private static async Task<(FaultFileSystem Fs, SqliteDatabase Db, WriteTransaction Tx)> PrepareAsync(bool restarts)
    {
        FaultFileSystem fs = Fixture();
        SqliteDatabase db = await OpenWalAsync(fs);
        await CommitAsync(db, (2, 0x02), (6, 0x66));
        if (restarts)
            await db.CheckpointAsync(None);
        await ImageAsync(db);
        WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        await MarkAsync(tx, 3, 0x33);
        return (fs, db, tx);
    }

    private static async Task ChangeLogAsync(FaultFileSystem fs, string change)
    {
        byte[] log = fs.ReadFile("db-wal")!;
        if (change is "delete" or "replace")
            await fs.DeleteAsync("db-wal", None);
        if (change == "delete")
            return;
        SqliteOpenMode mode = change == "replace" ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite;
        using SqliteFile other = await fs.OpenAsync("db-wal", mode, None);
        switch (change)
        {
            case "truncate":
                await other.TruncateAsync(0, None);
                break;
            case "append":
                await other.WriteAsync(log.Length, new byte[Frame], None);
                break;
            default:
                byte[] salt = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(salt, BinaryPrimitives.ReadUInt32BigEndian(log.AsSpan(16)) + 1);
                await other.WriteAsync(0, log, None);
                await other.WriteAsync(16, salt, None);
                break;
        }
    }
}

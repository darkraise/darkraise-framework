using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D2 at the pager: lost locks, a change counter another process wrote, and a spilled journal another process rolled
// back are caught before the engine writes, and it writes nothing more.
public sealed class LostLockTests
{
    private const long LockOffset = 0x40000000;

    private static bool Writes(FaultFileSystem fs, int start) => fs.Trace.Any(op => op.Index >= start);

    [Fact]
    public async Task Locks_another_process_took_after_they_were_dropped_fail_the_commit_and_nothing_more_is_written()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        fs.DropLocks("db");
        using IDisposable native = fs.HoldExternalLock("db", LockOffset + 1, 1, shared: false);
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));

        Assert.False(lost.IsTransient);
        await tx.RollbackAsync(None);
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
        Assert.False(Writes(fs, start));
    }

    [Fact]
    public async Task A_change_counter_another_process_wrote_fails_the_next_transaction()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        using (SqliteFile other = await fs.OpenAsync("db", SqliteOpenMode.ReadWrite, None))
        {
            byte[] counter = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(counter, ChangeCounter(fs.ReadFile("db")!) + 5);
            await other.WriteAsync(24, counter, None);
        }

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
    }

    [Fact]
    public async Task The_engine_s_own_commits_keep_the_change_counter_check_passing()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        for (int round = 0; round < 3; round++)
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 1; page <= 5; page++)
                await MarkAsync(tx, page, (byte)round);
            await tx.CommitAsync(None);
        }
        using ReadTransaction read = await db.BeginReadAsync(None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_spilled_journal_deleted_or_truncated_before_the_commit_marks_the_engine_lost(bool delete)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 4; page++)
            await MarkAsync(tx, page, 0xEE);
        if (delete)
        {
            await fs.DeleteAsync("db-journal", None);
        }
        else
        {
            using SqliteFile other = await fs.OpenAsync("db-journal", SqliteOpenMode.ReadWrite, None);
            await other.TruncateAsync(0, None);
        }
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));

        Assert.False(lost.IsTransient);
        Assert.False(Writes(fs, start));
        await tx.RollbackAsync(None);
        Assert.False(Writes(fs, start));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
    }

    [Fact]
    public async Task Locks_lost_before_a_spill_fail_it_and_nothing_more_is_written()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        await MarkAsync(tx, 3, 0x33);
        (await tx.GetWritablePageAsync(4, None))[100] = 0x44;
        fs.DropLocks("db");
        using IDisposable native = fs.HoldExternalLock("db", LockOffset + 1, 1, shared: false);
        int start = fs.Operations;

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.SpillIfNeededAsync(None));

        await tx.RollbackAsync(None);
        Assert.False(Writes(fs, start));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
    }

    [Fact]
    public async Task A_check_that_ended_the_transaction_before_a_spill_leaves_the_next_writer_s_hold_alone()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(
            fs,
            Options(cachePages: 2) with
            {
                BusyTimeout = TimeSpan.FromMilliseconds(50),
            }
        );
        WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        await MarkAsync(tx, 3, 0x33);
        (await tx.GetWritablePageAsync(4, None))[100] = 0x44;
        // The spill's first operation is D2's read of the change counter.
        fs.Fail(fs.Operations, FaultKind.IoError);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.SpillIfNeededAsync(None));

        Assert.Equal(before, fs.ReadFile("db"));
        await using WriteTransaction next = await db.BeginWriteAsync(None);
        await tx.RollbackAsync(None);
        await tx.DisposeAsync();
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
    }
}

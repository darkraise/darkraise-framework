using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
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

    [Fact]
    public async Task A_rollback_after_another_process_rolled_the_spill_back_and_committed_writes_nothing()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        byte[] theirs = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 4; page++)
            await MarkAsync(tx, page, 0xEE);
        Assert.NotEqual(theirs, fs.ReadFile("db"));
        theirs[^1] ^= 0xFF;
        BinaryPrimitives.WriteUInt32BigEndian(theirs.AsSpan(24), ChangeCounter(theirs) + 1);
        // As a native process in PERSIST mode leaves the journal: its header zeroed, the engine's records still behind it.
        byte[] journal = fs.ReadFile("db-journal")!;
        journal.AsSpan(0, RollbackJournal.HeaderBytes).Clear();
        await WriteElsewhereAsync(fs, "db", theirs);
        await WriteElsewhereAsync(fs, "db-journal", journal);
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.RollbackAsync(None));

        Assert.False(lost.IsTransient);
        Assert.False(Writes(fs, start));
        Assert.Equal(theirs, fs.ReadFile("db"));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
    }

    [Fact]
    public async Task A_rollback_leaves_the_journal_another_process_writes_alone()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        byte[] theirs = SqliteFixtures.Bytes("hot-spilled.db-journal");
        await WriteElsewhereAsync(fs, "db-journal", theirs);
        using IDisposable native = fs.HoldExternalLock("db", LockOffset + 1, 1, shared: false);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.RollbackAsync(None));

        Assert.Equal(theirs, fs.ReadFile("db-journal"));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_page_is_journaled_once_another_process_holds_a_lock(bool first)
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        if (!first)
            await MarkAsync(tx, 2, 0x22);
        fs.DropLocks("db");
        using IDisposable native = fs.HoldExternalLock("db", LockOffset + 1, 1, shared: false);
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.GetWritablePageAsync(3, None));

        Assert.False(lost.IsTransient);
        await tx.RollbackAsync(None);
        Assert.False(Writes(fs, start));
        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
    }

    // The other process got in, wrote its journal and pages and died, so it holds no lock and the change counter may
    // still be the engine's; its journal is what the next open recovers from.
    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("first change")]
    [InlineData("next change")]
    public async Task A_hot_journal_another_process_left_behind_is_found_and_kept(string when)
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        byte[] theirs = SqliteFixtures.Bytes("hot-spilled.db-journal");
        await using SqliteDatabase db = await OpenAsync(fs);
        WriteTransaction? tx = when.EndsWith("change", StringComparison.Ordinal) ? await db.BeginWriteAsync(None) : null;
        if (when == "next change")
            await MarkAsync(tx!, 2, 0x22);
        await WriteElsewhereAsync(fs, "db-journal", theirs);
        int start = fs.Operations;

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
        {
            if (when == "read")
                await db.BeginReadAsync(None);
            else if (when == "write")
                await db.BeginWriteAsync(None);
            else
                await tx!.GetWritablePageAsync(3, None);
        });

        Assert.False(lost.IsTransient);
        if (tx is not null)
            await tx.DisposeAsync();
        await db.DisposeAsync();
        Assert.False(Writes(fs, start));
        Assert.Equal(theirs, fs.ReadFile("db-journal"));
    }

    // A journal write that failed may have reached the file in part; the rollback must still know the file as its own.
    [Fact]
    public async Task A_failed_journal_write_after_a_spill_does_not_pass_for_another_process_s()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 4; page++)
            await MarkAsync(tx, page, 0xEE);
        await tx.GetPageAsync(5, None);
        int append = await FirstWriteAsync(cachePages: 2);
        fs.Fail(append, FaultKind.DiskFull);

        await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.GetWritablePageAsync(5, None));
        byte[] journal = fs.ReadFile("db-journal")!;
        using (SqliteFile partial = await fs.OpenAsync("db-journal", SqliteOpenMode.ReadWrite, None))
            await partial.WriteAsync(journal.Length, new byte[100], None);
        await tx.RollbackAsync(None);

        Assert.Equal(before, fs.ReadFile("db"));
        using ReadTransaction read = await db.BeginReadAsync(None);
    }

    // The number of the write that journals page 5 in the transaction above, from a run without a fault.
    private static async Task<int> FirstWriteAsync(int cachePages)
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: cachePages));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 4; page++)
            await MarkAsync(tx, page, 0xEE);
        await tx.GetPageAsync(5, None);
        int start = fs.Operations;
        await tx.GetWritablePageAsync(5, None);
        return fs.Trace.First(op => op.Index >= start && op.Kind == FileOperationKind.Write).Index;
    }

    // Another process's write, which it could make because the locks were dropped: the file then holds these bytes.
    private static async Task WriteElsewhereAsync(FaultFileSystem fs, string path, byte[] bytes)
    {
        fs.DropLocks("db");
        using SqliteFile other = await fs.OpenAsync(path, SqliteOpenMode.ReadWriteCreate, None);
        await other.TruncateAsync(0, None);
        await other.WriteAsync(0, bytes, None);
    }
}

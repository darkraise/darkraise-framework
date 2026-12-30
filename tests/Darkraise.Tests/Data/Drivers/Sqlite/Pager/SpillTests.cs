using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D5 and D8: a write transaction whose changed pages outgrow the cache spills them into the database before its commit.
public sealed class SpillTests
{
    private const int PageSize = 4096;
    private const int Record = PageSize + 8;

    [Fact]
    public async Task A_spill_makes_the_journal_durable_starts_a_new_segment_and_writes_pages_without_a_database_sync()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        await MarkAsync(tx, 3, 0x33);
        int start = fs.Operations;

        await MarkAsync(tx, 4, 0x44);

        long segment = RollbackJournal.Align(512 + 3 * Record);
        Assert.Equal(
            [
                "Write db-journal @" + (512 + 2 * Record) + "+" + Record,
                "Sync db-journal",
                "Write db-journal @0+12",
                "Sync db-journal",
                "Write db-journal @" + segment + "+512",
                "Write db @4096+4096",
                "Write db @8192+4096",
                "Write db @12288+4096",
            ],
            TraceFrom(fs, start)
        );
        await MarkAsync(tx, 5, 0x55);
        await tx.CommitAsync(None);
        byte[] image = fs.ReadFile("db")!;
        for (uint page = 2; page <= 5; page++)
            Assert.Equal((byte)(page * 0x11), Mark(image, PageSize, page));
    }

    [Fact]
    public async Task A_rollback_after_a_spill_writes_the_originals_back_and_syncs_before_finalizing_the_journal()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 5; page++)
            await MarkAsync(tx, page, 0xEE);
        await tx.AllocatePageAsync(None);
        await tx.AllocatePageAsync(None);
        await tx.AllocatePageAsync(None);
        Assert.NotEqual(before, fs.ReadFile("db"));
        int start = fs.Operations;

        await tx.RollbackAsync(None);

        Assert.Equal(before, fs.ReadFile("db"));
        List<string> trace = TraceFrom(fs, start);
        Assert.True(trace.IndexOf("Sync db") < trace.IndexOf("Truncate db-journal 0"), string.Join('\n', trace));
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await read.GetPageAsync(2, None));
    }

    // D5: a cancellation is honoured before a spill's first write and not after it.
    [Fact]
    public async Task A_cancellation_stops_a_spill_before_its_first_write_only()
    {
        int stopped = 0;
        int finished = 0;
        while (true)
        {
            FaultFileSystem fs = Fixture();
            await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 2; page <= 4; page++)
                (await tx.GetWritablePageAsync(page, None)).AsSpan().Fill((byte)page);
            using var cancel = new CancellationTokenSource();
            int start = fs.Operations;
            fs.CancelAt(start + stopped + finished, cancel);

            Exception? error = await Xunit.Record.ExceptionAsync(async () => await tx.SpillIfNeededAsync(cancel.Token));

            fs.ClearFaults();
            if (error is OperationCanceledException)
            {
                Assert.Equal(0, finished);
                Assert.True(tx.IsRollbackOnly);
                Assert.Empty(TraceFrom(fs, start));
                stopped++;
                continue;
            }
            Assert.Null(error);
            Assert.Equal("Write db @12288+4096", TraceFrom(fs, start)[^1]);
            await tx.CommitAsync(None);
            if (!cancel.IsCancellationRequested)
                break;
            finished++;
        }
        Assert.True(stopped > 0 && finished > 5, $"{stopped} stopped, {finished} finished");
    }

    // Page 1 is spilled with the new change counter, which the rollback takes out of the file again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_next_transaction_works_after_a_spill_of_page_1_was_rolled_back(bool commitFails)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 1; page <= 4; page++)
                await MarkAsync(tx, page, 0xEE);
            if (commitFails)
            {
                fs.Fail(fs.Operations, FaultKind.IoError);
                var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));
                Assert.False(failed.OutcomeUnknown);
            }
            else
            {
                await tx.RollbackAsync(None);
            }
        }

        await using (WriteTransaction next = await db.BeginWriteAsync(None))
        {
            await MarkAsync(next, 2, 0x22);
            await next.CommitAsync(None);
        }

        Assert.Equal(0x22, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    [Theory]
    [InlineData((int)JournalMode.Truncate, (int)LossPattern.Seeded)]
    [InlineData((int)JournalMode.Truncate, (int)LossPattern.DropUnsynced)]
    [InlineData((int)JournalMode.Persist, (int)LossPattern.Seeded)]
    [InlineData((int)JournalMode.Persist, (int)LossPattern.KeepUnsynced)]
    [InlineData((int)JournalMode.Delete, (int)LossPattern.Seeded)]
    public async Task A_crash_at_any_operation_of_a_spilled_transaction_leaves_the_state_before_or_after_it(
        int modeValue,
        int patternValue
    )
    {
        var mode = (JournalMode)modeValue;
        var pattern = (LossPattern)patternValue;
        FaultFileSystem fs = Fixture();
        byte[] before;
        int start;
        await using (SqliteDatabase db = await OpenAsync(fs, Options(mode, cachePages: 2)))
        {
            await using (WriteTransaction first = await db.BeginWriteAsync(None))
            {
                await MarkAsync(first, 9, 0x99);
                await first.CommitAsync(None);
            }
            before = fs.ReadFile("db")!;
            start = fs.Operations;
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 2; page <= 7; page++)
                await MarkAsync(tx, page, (byte)page);
            await MarkAsync(tx, 3, 0xEE);
            await tx.AllocatePageAsync(None);
            await tx.CommitAsync(None);
        }
        byte[] after = fs.ReadFile("db")!;
        int end = fs.Operations;

        for (int at = start; at <= end; at++)
        {
            FaultFileSystem crashed = fs.Crash(at, pattern, seed: at, inFlightFrom: start);
            await using (await OpenAsync(crashed, Options(mode))) { }
            byte[] image = crashed.ReadFile("db")!;
            if (at == end)
                Assert.Equal(after, image);
            else
                Assert.True(image.AsSpan().SequenceEqual(before) || image.AsSpan().SequenceEqual(after), $"crash at {at}");
        }
    }

    [Fact]
    public async Task A_spill_that_readers_outlast_leaves_the_pages_in_memory_until_the_commit()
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
        ReadTransaction read = await db.BeginReadAsync(None);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);

        for (uint page = 2; page <= 6; page++)
            await MarkAsync(tx, page, 0xEE);

        Assert.Equal(before, fs.ReadFile("db"));
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await read.GetPageAsync(2, None));
        Assert.False(db.Engine.Gate.IsPending);
        read.Dispose();
        await tx.CommitAsync(None);
        Assert.Equal(0xEE, Mark(fs.ReadFile("db")!, PageSize, 6));
    }

    [Fact]
    public async Task New_readers_wait_while_a_transaction_holds_its_spilled_pages_in_the_file()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(
            fs,
            Options(cachePages: 2) with
            {
                BusyTimeout = TimeSpan.FromMilliseconds(50),
            }
        );
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 4; page++)
            await MarkAsync(tx, page, 0xEE);
        Assert.True(db.Engine.Gate.IsExclusive);

        await Assert.ThrowsAsync<Darkraise.Data.Drivers.DatabaseConnectionException>(async () => await db.BeginReadAsync(None));

        await tx.RollbackAsync(None);
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.NotEqual(0xEE, (await read.GetPageAsync(2, None))[100]);
    }
}

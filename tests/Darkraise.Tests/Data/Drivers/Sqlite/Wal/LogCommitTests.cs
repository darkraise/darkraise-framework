using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D7: what a commit appends to the log, and what a crash at any of its operations leaves.
public sealed class LogCommitTests
{
    [Fact]
    public async Task A_commit_appends_its_pages_and_syncs_the_log_after_the_first_wrote_the_header()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        byte[] file = fs.ReadFile("db")!;
        int start = fs.Operations;

        await CommitAsync(db, (3, 0x33), (2, 0x22));

        Assert.Equal(
            [
                "Write db-wal @0+32",
                "Sync db-wal",
                "Write db-wal @32+" + Frame,
                "Write db-wal @" + (32 + Frame) + "+" + Frame,
                "Sync db-wal",
            ],
            TraceFrom(fs, start)
        );
        start = fs.Operations;
        await CommitAsync(db, (2, 0x23));
        Assert.Equal(["Write db-wal @" + (32 + 2 * Frame) + "+" + Frame, "Sync db-wal"], TraceFrom(fs, start));
        Assert.Equal(file, fs.ReadFile("db"));
        ScannedLog log = await ScanAsync(fs);
        Assert.Equal((3u, 9u), (log.Mark, log.PageCount));
        Assert.Equal([1u, 3u], [log.Index!.Find(2, 2), log.Index.Find(2, 3)]);
        Assert.Equal(0x23, await MarkOfAsync(db.Engine.Store, 2));
        Assert.Equal(0x33, await MarkOfAsync(db.Engine.Store, 3));
    }

    [Fact]
    public async Task A_transaction_that_changes_nothing_writes_nothing()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        int start = fs.Operations;

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await tx.GetPageAsync(2, None);
            await tx.CommitAsync(None);
        }

        Assert.Empty(TraceFrom(fs, start));
    }

    [Fact]
    public async Task A_commit_that_changes_the_page_count_writes_page_1_with_it()
    {
        FaultFileSystem fs = Fixture();
        await using (SqliteDatabase db = await OpenWalAsync(fs))
        {
            uint counter = db.Engine.Store.Header.ChangeCounter;
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                await MarkAsync(tx, await tx.AllocatePageAsync(None), 0x10);
                await tx.CommitAsync(None);
            }
            using (ReadTransaction read = await db.BeginReadAsync(None))
            {
                Assert.Equal((10u, 10u, counter + 1), (read.PageCount, read.Header.StatedPageCount, read.Header.ChangeCounter));
                Assert.True(read.Header.HasValidPageCount);
            }
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                await tx.SetPageCountAsync(6, None);
                await tx.CommitAsync(None);
            }
            using (ReadTransaction read = await db.BeginReadAsync(None))
                Assert.Equal((6u, 6u), (read.PageCount, read.Header.StatedPageCount));
        }
        Assert.Equal(6 * PageSize, fs.ReadFile("db")!.Length);
    }

    [Fact]
    public async Task A_page_dropped_and_allocated_again_starts_zeroed_and_reaches_the_database()
    {
        FaultFileSystem fs = Fixture();
        await using (SqliteDatabase db = await OpenWalAsync(fs))
        {
            await CommitAsync(db, (9, 0x99));
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                await tx.SetPageCountAsync(8, None);
                await tx.CommitAsync(None);
            }
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                Assert.Equal(9u, await tx.AllocatePageAsync(None));
                Assert.Equal(new byte[PageSize], await tx.GetPageAsync(9, None));
                await tx.CommitAsync(None);
            }
            Assert.Equal(0, await MarkOfAsync(db.Engine.Store, 9));
        }
        Assert.Equal(new byte[PageSize], fs.ReadFile("db")!.AsSpan(8 * PageSize).ToArray());
    }

    [Fact]
    public async Task A_transaction_larger_than_one_write_reads_back_and_recovers()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 20));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (int i = 0; i < 200; i++)
                (await tx.GetWritablePageAsync(await tx.AllocatePageAsync(None), None))[DatabaseHeader.Size] = (byte)i;
            await tx.CommitAsync(None);
        }
        byte[] image = await ImageAsync(db);
        Assert.Equal(209 * PageSize, image.Length);
        for (uint page = 10; page <= 209; page++)
            Assert.Equal((byte)(page - 10), Mark(image, PageSize, page));

        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.DropUnsynced, 0, fs.Operations)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_spill_appends_frames_without_a_sync_or_a_wait_and_ends_as_the_transaction_does(bool commit)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        await CommitAsync(db, (2, 0x02), (5, 0x05));
        byte[] before = await ImageAsync(db);
        using ReadTransaction reader = await db.BeginReadAsync(None);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            int start = fs.Operations;
            for (uint page = 1; page <= 7; page++)
                await MarkAsync(tx, page, 0xEE);
            Assert.Equal(["Write db-wal @" + (32 + 2 * Frame) + "+" + 3 * Frame], TraceFrom(fs, start).Take(1));
            Assert.DoesNotContain("Sync db-wal", TraceFrom(fs, start));
            Assert.Equal(0xEE, await MarkOfAsync(tx, 2));
            Assert.Equal(before, await ImageAsync(reader));
            Assert.Equal(before, await ImageAsync(db));
            if (commit)
                await tx.CommitAsync(None);
            else
                await tx.RollbackAsync(None);
        }

        Assert.Equal(before, await ImageAsync(reader));
        byte[] after = await ImageAsync(db);
        if (commit)
            Assert.Equal(0xEE, Mark(after, PageSize, 2));
        else
            Assert.Equal(before, after);
        Assert.Equal(after, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations)));

        await CommitAsync(db, (3, 0x33));
        byte[] next = await ImageAsync(db);
        Assert.Equal(0x33, Mark(next, PageSize, 3));
        Assert.Equal(next, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations)));
    }

    [Theory]
    [MemberData(nameof(Patterns), MemberType = typeof(Logs))]
    public async Task A_crash_at_any_operation_of_a_spilled_transaction_leaves_the_state_before_or_after_it(int pattern)
    {
        FaultFileSystem fs = Fixture();
        SqliteEngineOptions options = Options(cachePages: 2);
        await using SqliteDatabase db = await OpenWalAsync(fs, options);
        await CommitAsync(db, (9, 0x99));
        byte[] before = await ImageAsync(db);
        int start = fs.Operations;
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 2; page <= 7; page++)
                await MarkAsync(tx, page, (byte)page);
            await MarkAsync(tx, 3, 0xEE);
            await tx.AllocatePageAsync(None);
            await tx.CommitAsync(None);
        }
        byte[] after = await ImageAsync(db);

        await AssertBeforeOrAfterAsync(fs, start, (LossPattern)pattern, before, after);
    }

    [Theory]
    [MemberData(nameof(Patterns), MemberType = typeof(Logs))]
    public async Task A_crash_while_the_log_restarts_leaves_the_state_before_or_after_the_transaction(int pattern)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        // Every frame of the old run is a commit with an older page 2. A frame of the new run that reached the disk before
        // its header would leave some of them sound, to be played back over the newer database.
        for (byte mark = 1; mark <= 8; mark++)
            await CommitAsync(db, (2, mark));
        await db.CheckpointAsync(None);
        byte[] before = await ImageAsync(db);
        int start = fs.Operations;
        await CommitAsync(db, (2, 0x22), (3, 0x33), (4, 0x44), (5, 0x55), (6, 0x66), (7, 0x77));
        byte[] after = await ImageAsync(db);
        Assert.Equal("Write db-wal @0+32", TraceFrom(fs, start)[0]);

        await AssertBeforeOrAfterAsync(fs, start, (LossPattern)pattern, before, after);
    }

    [Fact]
    public async Task Opening_a_wal_database_beside_no_log_creates_one_that_the_path_check_can_watch()
    {
        FaultFileSystem fs = Fixture();
        await using (await OpenWalAsync(fs)) { }
        await fs.DeleteAsync("db-wal", None);

        await using SqliteDatabase db = await OpenAsync(fs);

        Assert.True(fs.Exists("db-wal"));
        await CommitAsync(db, (2, 0x22));
        Assert.Equal(0x22, await MarkOfAsync(db.Engine.Store, 2));
    }

    [Fact]
    public async Task Pages_read_in_order_are_read_ahead_without_the_ones_the_log_holds()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            while (tx.PageCount < 40)
                await MarkAsync(tx, await tx.AllocatePageAsync(None), (byte)tx.PageCount);
            await tx.CommitAsync(None);
        }
        await db.CheckpointAsync(None);
        await CommitAsync(db, (20, 0xEE), (21, 0xEF));
        db.Engine.Store.ClearCache();

        using (ReadTransaction read = await db.BeginReadAsync(None))
        {
            await read.GetPageAsync(12, None);
            await read.GetPageAsync(13, None);
            Assert.False(read.Store.Current.Cache.Contains(20));
            Assert.True(read.Store.Current.Cache.Contains(22));
            for (uint page = 14; page <= 40; page++)
                Assert.Equal(
                    page switch
                    {
                        20 => 0xEE,
                        21 => 0xEF,
                        _ => (byte)page,
                    },
                    await MarkOfAsync(read, page)
                );
        }
        await db.CheckpointAsync(None);
        Assert.Equal(0xEE, await MarkOfAsync(db.Engine.Store, 20));
    }

    // Every operation from start on, under several seeds where the pattern draws them: the reopened database is one of the
    // two states, and the one after once the transaction's commit returned.
    private static async Task AssertBeforeOrAfterAsync(
        FaultFileSystem fs,
        int start,
        LossPattern pattern,
        byte[] before,
        byte[] after
    )
    {
        Assert.NotEqual(before, after);
        int end = fs.Trace[^1].Index + 1;
        int seeds = pattern is LossPattern.Seeded or LossPattern.DirectoryLoss ? 24 : 1;
        for (int at = start; at <= end; at++)
        {
            for (int seed = 0; seed < seeds; seed++)
            {
                byte[] image = await ReopenedImageAsync(fs.Crash(at, pattern, seed, inFlightFrom: start));
                Assert.True(
                    image.AsSpan().SequenceEqual(after) || (at < end && image.AsSpan().SequenceEqual(before)),
                    $"crash at {at}, seed {seed}"
                );
            }
        }
    }
}

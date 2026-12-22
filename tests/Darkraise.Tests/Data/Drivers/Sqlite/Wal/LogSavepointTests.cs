using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D6 in WAL mode: rolling back to a savepoint forgets the frames spilled after it.
public sealed class LogSavepointTests
{
    [Fact]
    public async Task Nested_savepoints_roll_back_and_release_as_in_rollback_mode()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 4, 0x40);
        byte original = await MarkOfAsync(tx, 5);

        tx.Savepoint("outer");
        await MarkAsync(tx, 4, 0x41);
        tx.Savepoint("inner");
        await MarkAsync(tx, 4, 0x42);
        await MarkAsync(tx, 5, 0x52);
        await tx.RollbackToAsync("inner", None);
        Assert.Equal((0x41, original), (await MarkOfAsync(tx, 4), await MarkOfAsync(tx, 5)));
        await MarkAsync(tx, 5, 0x53);
        tx.Release("inner");
        await tx.RollbackToAsync("outer", None);
        Assert.Equal((0x40, original), (await MarkOfAsync(tx, 4), await MarkOfAsync(tx, 5)));

        await tx.CommitAsync(None);
        Assert.Equal((0x40, original), (await MarkOfAsync(db.Engine.Store, 4), await MarkOfAsync(db.Engine.Store, 5)));
    }

    [Fact]
    public async Task A_page_changed_before_the_savepoint_and_first_spilled_after_it_keeps_its_change()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            tx.Savepoint("a");
            for (uint page = 3; page <= 6; page++)
                await MarkAsync(tx, page, 0xEE);

            await tx.RollbackToAsync("a", None);

            Assert.Equal(0x22, await MarkOfAsync(tx, 2));
            Assert.NotEqual(0xEE, await MarkOfAsync(tx, 3));
            await tx.CommitAsync(None);
        }
        Assert.Equal(0x22, await MarkOfAsync(db.Engine.Store, 2));
        Assert.NotEqual(0xEE, await MarkOfAsync(db.Engine.Store, 3));
        byte[] image = await ImageAsync(db);
        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.DropUnsynced, 0, fs.Operations)));
    }

    [Fact]
    public async Task A_rollback_to_restores_spilled_pages_and_the_page_count_and_reuses_the_frames()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, (byte)page);
            uint frames = db.Engine.Log!.Position.Frames;
            Assert.Equal(3u, frames);
            tx.Savepoint("a");
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, 0xEE);
            for (int i = 0; i < 4; i++)
                await MarkAsync(tx, await tx.AllocatePageAsync(None), 0xEE);
            Assert.True(db.Engine.Log.Position.Frames > frames);

            await tx.RollbackToAsync("a", None);

            Assert.Equal((frames, 9u), (db.Engine.Log.Position.Frames, tx.PageCount));
            for (uint page = 2; page <= 4; page++)
                Assert.Equal((byte)page, await MarkOfAsync(tx, page));
            Assert.Equal(10u, await tx.AllocatePageAsync(None));
            Assert.Equal(0, await MarkOfAsync(tx, 10));
            await tx.CommitAsync(None);
        }
        byte[] image = await ImageAsync(db);
        Assert.Equal(10 * PageSize, image.Length);
        Assert.Equal((byte)3, Mark(image, PageSize, 3));
        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.KeepUnsynced, 0, fs.Operations)));
    }

    [Fact]
    public async Task A_savepoint_opened_before_the_transaction_restarts_the_log_rolls_back_to_its_start()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: 2));
        for (byte mark = 1; mark <= 5; mark++)
            await CommitAsync(db, (2, mark), (3, mark));
        await db.CheckpointAsync(None);
        Assert.Equal(10u, db.Engine.Log!.Frames);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            tx.Savepoint("a");
            for (uint page = 2; page <= 6; page++)
                await MarkAsync(tx, page, 0xEE);
            Assert.Equal(0u, db.Engine.Log.Frames);

            await tx.RollbackToAsync("a", None);

            Assert.Equal(5, await MarkOfAsync(tx, 2));
            await MarkAsync(tx, 4, 0x44);
            await tx.CommitAsync(None);
        }
        byte[] image = await ImageAsync(db);
        Assert.Equal((5, 5, 0x44), (Mark(image, PageSize, 2), Mark(image, PageSize, 3), Mark(image, PageSize, 4)));
        Assert.Equal(image, await ReopenedImageAsync(fs.Crash(fs.Operations, LossPattern.DropUnsynced, 0, fs.Operations)));
    }
}

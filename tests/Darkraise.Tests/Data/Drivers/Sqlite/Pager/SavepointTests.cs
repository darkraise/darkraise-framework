using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D6: nested savepoints over the main journal and the sub-journal.
public sealed class SavepointTests
{
    private const int PageSize = 4096;

    private static async Task<byte> MarkOfAsync(WriteTransaction tx, uint page) => (await tx.GetPageAsync(page, None))[100];

    [Fact]
    public async Task Rollback_to_restores_the_pages_changed_inside_and_keeps_the_savepoint_open()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x20);
        byte original3 = await MarkOfAsync(tx, 3);

        tx.Savepoint("a");
        await MarkAsync(tx, 2, 0x21);
        await MarkAsync(tx, 3, 0x31);
        await tx.RollbackToAsync("a", None);

        Assert.Equal(0x20, await MarkOfAsync(tx, 2));
        Assert.Equal(original3, await MarkOfAsync(tx, 3));
        await MarkAsync(tx, 2, 0x22);
        await tx.RollbackToAsync("A", None);
        Assert.Equal(0x20, await MarkOfAsync(tx, 2));

        await tx.CommitAsync(None);
        byte[] image = fs.ReadFile("db")!;
        Assert.Equal(0x20, Mark(image, PageSize, 2));
        Assert.Equal(original3, Mark(image, PageSize, 3));
    }

    [Fact]
    public async Task A_released_inner_savepoint_keeps_its_changes_until_the_outer_one_rolls_back()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 4, 0x40);

        tx.Savepoint("outer");
        await MarkAsync(tx, 4, 0x41);
        tx.Savepoint("inner");
        await MarkAsync(tx, 4, 0x42);
        await MarkAsync(tx, 5, 0x52);
        tx.Release("inner");
        Assert.Equal(0x42, await MarkOfAsync(tx, 4));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await tx.RollbackToAsync("inner", None));

        await tx.RollbackToAsync("outer", None);
        Assert.Equal(0x40, await MarkOfAsync(tx, 4));
        tx.Release("outer");
        await tx.CommitAsync(None);
        Assert.Equal(0x40, Mark(fs.ReadFile("db")!, PageSize, 4));
    }

    [Fact]
    public async Task Rolling_back_an_outer_savepoint_closes_the_inner_ones()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        tx.Savepoint("outer");
        await MarkAsync(tx, 2, 0x21);
        tx.Savepoint("inner");
        await MarkAsync(tx, 2, 0x22);

        await tx.RollbackToAsync("outer", None);

        Assert.Throws<InvalidOperationException>(() => tx.Release("inner"));
        Assert.NotEqual(0x21, await MarkOfAsync(tx, 2));
    }

    [Fact]
    public async Task Rollback_to_restores_the_page_count_and_the_pages_a_truncation_dropped()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint grown = await tx.AllocatePageAsync(None);
        await MarkAsync(tx, grown, 0x70);

        tx.Savepoint("a");
        await tx.AllocatePageAsync(None);
        Assert.Equal(grown + 1, tx.PageCount);
        await tx.RollbackToAsync("a", None);
        Assert.Equal(grown, tx.PageCount);

        await tx.SetPageCountAsync(4, None);
        await tx.RollbackToAsync("a", None);
        Assert.Equal(grown, tx.PageCount);
        Assert.Equal(0x70, await MarkOfAsync(tx, grown));

        await tx.CommitAsync(None);
        byte[] image = fs.ReadFile("db")!;
        Assert.Equal((int)grown * PageSize, image.Length);
        Assert.Equal(0x70, Mark(image, PageSize, grown));
    }

    [Fact]
    public async Task The_sub_journal_moves_to_a_temporary_file_past_its_memory_budget()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options() with { SubJournalMemoryBytes = PageSize });
        int start = fs.Operations;
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, (byte)page);
            tx.Savepoint("a");
            for (uint page = 2; page <= 4; page++)
                await MarkAsync(tx, page, 0xEE);
            Assert.Contains("Create temporary-0", TraceFrom(fs, start));

            await tx.RollbackToAsync("a", None);

            for (uint page = 2; page <= 4; page++)
                Assert.Equal((byte)page, await MarkOfAsync(tx, page));
            await tx.CommitAsync(None);
        }
        Assert.Contains("Delete temporary-0", TraceFrom(fs, start));
        Assert.False(fs.Exists("temporary-0"));
    }

    [Fact]
    public async Task A_savepoint_after_a_spill_restores_the_spilled_pages()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        for (uint page = 2; page <= 5; page++)
            await MarkAsync(tx, page, (byte)page);
        Assert.Equal((byte)2, Mark(fs.ReadFile("db")!, PageSize, 2));

        tx.Savepoint("a");
        await MarkAsync(tx, 2, 0xEE);
        await tx.RollbackToAsync("a", None);

        Assert.Equal((byte)2, await MarkOfAsync(tx, 2));
        await tx.CommitAsync(None);
        Assert.Equal((byte)2, Mark(fs.ReadFile("db")!, PageSize, 2));
    }
}

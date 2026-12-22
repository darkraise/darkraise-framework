using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D14: a cache miss right after the last one reads the following pages in the same read. The pages it brings in are the
// committed ones: a spilled transaction's pages it reads from the file leave the cache when that transaction rolls back.
public sealed class ReadAheadTests
{
    private const int PageSize = 4096;
    private const uint Pages = 40;

    [Fact]
    public async Task Pages_read_in_order_bring_the_pages_after_them_into_the_cache()
    {
        FaultFileSystem fs = await MarkedFileAsync();
        byte[] image = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);
        using ReadTransaction tx = await db.BeginReadAsync(None);

        await tx.GetPageAsync(2, None);
        Assert.Equal(1, tx.Store.CachedPages);
        await tx.GetPageAsync(3, None);

        Assert.Equal(1 + (int)Math.Min(PageStore.ReadAheadBytes / PageSize, Pages - 2), tx.Store.CachedPages);
        for (uint page = 1; page <= Pages; page++)
            Assert.Equal(image.AsSpan((int)(page - 1) * PageSize, PageSize).ToArray(), await tx.GetPageAsync(page, None));
        Assert.Equal((int)Pages, tx.Store.CachedPages);
    }

    [Fact]
    public async Task A_read_ahead_stops_at_the_committed_page_count()
    {
        FaultFileSystem fs = await MarkedFileAsync();
        await using SqliteDatabase db = await OpenAsync(fs);
        using ReadTransaction tx = await db.BeginReadAsync(None);

        await tx.GetPageAsync(Pages - 2, None);
        await tx.GetPageAsync(Pages - 1, None);

        Assert.Equal(3, tx.Store.CachedPages);
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => tx.GetPageAsync(Pages + 1, None).AsTask());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Spilled_pages_a_read_ahead_brings_in_hold_what_the_transaction_ends_with(bool commit)
    {
        FaultFileSystem fs = await MarkedFileAsync();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 8));
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 30; page <= Pages; page++)
                await MarkAsync(tx, page, 0xEE);
            Assert.True(tx.PageCount == Pages && db.Engine.Gate.IsExclusive);
            await tx.GetPageAsync(2, None);
            await tx.GetPageAsync(3, None);
            if (commit)
                await tx.CommitAsync(None);
            else
                await tx.RollbackAsync(None);
        }

        // Downwards, so that no read reads ahead and the pages the transaction's read-ahead cached are read first.
        using ReadTransaction read = await db.BeginReadAsync(None);
        for (uint page = Pages; page >= 2; page--)
        {
            byte expected = commit && page >= 30 ? (byte)0xEE : (byte)page;
            Assert.Equal(expected, (await read.GetPageAsync(page, None))[DatabaseHeader.Size]);
        }
    }

    // A file of Pages pages, each past page 1 marked with its number.
    private static async Task<FaultFileSystem> MarkedFileAsync()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        while (tx.PageCount < Pages)
            await tx.AllocatePageAsync(None);
        for (uint page = 2; page <= Pages; page++)
            await MarkAsync(tx, page, (byte)page);
        await tx.CommitAsync(None);
        return fs;
    }
}

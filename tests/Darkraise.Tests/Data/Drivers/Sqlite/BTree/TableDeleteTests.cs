using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// D9: rows deleted from table trees, overflow chains freed with them, down to an empty tree; freed pages go to the
// freelist and later inserts take them before the file grows.
public sealed class TableDeleteTests
{
    private const uint TableRoot = 2;

    [Theory]
    [InlineData("page-512.db")]
    [InlineData("page-4096.db")]
    [InlineData("overflow.db")]
    public async Task Rows_deleted_down_to_an_empty_tree_free_every_page_they_held(string fixture)
    {
        FaultFileSystem fs = Fixture(fixture);
        await using SqliteDatabase db = await OpenAsync(fs);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, TableRoot, None);
            List<List<string>> rows = await ReadAsync(tx, TableRoot);
            List<long> rowids = [.. rows.Select(r => long.Parse(r[0][4..], System.Globalization.CultureInfo.InvariantCulture))];

            foreach (long rowid in rowids.Where((_, i) => i % 2 == 1))
            {
                Assert.True(await cursor.SeekAsync(rowid, None));
                await cursor.DeleteAsync(None);
            }
            Assert.Equal(rows.Where((_, i) => i % 2 == 0).ToList(), await ReadAsync(tx, TableRoot));
            await AssertSoundAsync(tx, fixture);

            while (await cursor.LastAsync(None))
                await cursor.DeleteAsync(None);
            Assert.Empty(await ReadAsync(tx, TableRoot));
            BTreePage root = BTreePage.Parse(TableRoot, await tx.GetPageAsync(TableRoot, None), tx.UsableSize);
            Assert.True(root.IsLeaf);
            await AssertSoundAsync(tx, fixture);
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Empty(await ReadAsync(reopened.Store, TableRoot));
        Assert.True(reopened.Store.Header.FreelistCount > 0);
        await AssertSoundAsync(reopened.Store, fixture);
    }

    [Fact]
    public async Task Freed_pages_are_taken_again_before_the_file_grows()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("page-512.db"));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 4, None);
        for (long rowid = 1; rowid <= 2_000; rowid++)
            await cursor.InsertAsync(rowid, Row(rowid, "row " + rowid + new string('z', 30)), None);
        uint grown = tx.PageCount;

        while (await cursor.FirstAsync(None))
            await cursor.DeleteAsync(None);
        DatabaseHeader emptied = DatabaseHeader.Parse(await tx.GetPageAsync(1, None));
        Assert.True(emptied.FreelistCount > 100);
        await AssertSoundAsync(tx, "page-512.db");

        for (long rowid = 1; rowid <= 2_000; rowid++)
            await cursor.InsertAsync(rowid, Row(rowid, "row " + rowid + new string('z', 30)), None);
        Assert.Equal(grown, tx.PageCount);
        Assert.Equal(2_000, (await ReadAsync(tx, 4)).Count);
        await AssertSoundAsync(tx, "page-512.db");
    }

    [Fact]
    public async Task Rows_deleted_in_random_order_beside_inserts_read_back()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("page-1024.db"));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 4, None);
        var random = new Random(11);
        var model = new SortedDictionary<long, string>();
        for (int step = 0; step < 4_000; step++)
        {
            long rowid = random.Next(1, 800);
            if (model.ContainsKey(rowid) && random.Next(2) == 0)
            {
                Assert.True(await cursor.SeekAsync(rowid, None));
                await cursor.DeleteAsync(None);
                model.Remove(rowid);
            }
            else
            {
                string text = new('d', random.Next(10) == 0 ? random.Next(1_000, 5_000) : random.Next(0, 200));
                await cursor.InsertAsync(rowid, Row(rowid, text), None);
                model[rowid] = text;
            }
        }

        Assert.Equal([.. model.Select(r => Expected(r.Key, r.Value))], await ReadAsync(tx, 4));
        await AssertSoundAsync(tx, "page-1024.db");
    }
}

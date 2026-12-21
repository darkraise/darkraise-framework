using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// D9: table trees grown past one page through btree.c's balancing, appended, in random order, with overflow and
// replacements, rooted on page 1 and elsewhere; every tree reads back in order and passes the integrity check.
public sealed class TableBalanceTests
{
    // Each fixture's table "empty": a root leaf with no cell.
    private const uint EmptyRoot = 4;

    [Theory]
    [InlineData("page-512.db", 3_000)]
    [InlineData("page-4096.db", 5_000)]
    [InlineData("page-65536.db", 3_000)]
    public async Task Appended_rows_split_leaves_and_interior_pages(string fixture, int rows)
    {
        FaultFileSystem fs = Fixture(fixture);
        await using SqliteDatabase db = await OpenAsync(fs);
        var expected = new List<List<string>>();

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            for (long rowid = 1; rowid <= rows; rowid++)
            {
                string text = "row " + rowid + new string('x', (int)(rowid % 90));
                await cursor.InsertAsync(rowid, Row(rowid, text), None);
                expected.Add(Expected(rowid, text));
            }
            Assert.Equal(expected, await ReadAsync(tx, EmptyRoot));
            await AssertSoundAsync(tx, fixture);
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(expected, await ReadAsync(reopened.Store, EmptyRoot));
        await AssertSoundAsync(reopened.Store, fixture);
        Assert.True(await DepthAsync(reopened.Store, EmptyRoot) >= 2);
    }

    [Theory]
    [InlineData("page-512.db", 1)]
    [InlineData("page-1024.db", 2)]
    [InlineData("page-4096.db", 3)]
    public async Task Rows_in_random_order_and_sizes_with_overflow_and_replacements_read_back(string fixture, int seed)
    {
        FaultFileSystem fs = Fixture(fixture);
        await using SqliteDatabase db = await OpenAsync(fs);
        var random = new Random(seed);
        var rows = new SortedDictionary<long, string>();

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            for (int i = 0; i < 2_500; i++)
            {
                long rowid = random.Next(1, 1_500) * (random.Next(4) == 0 ? -1L : 1L);
                int length = random.Next(10) == 0 ? random.Next(500, 9_000) : random.Next(0, 120);
                string text = new((char)('a' + random.Next(26)), length);
                await cursor.InsertAsync(rowid, Row(rowid, text), None);
                rows[rowid] = text;
            }
            List<List<string>> expected = [.. rows.Select(r => Expected(r.Key, r.Value))];
            Assert.Equal(expected, await ReadAsync(tx, EmptyRoot));
            await AssertSoundAsync(tx, fixture);
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal([.. rows.Select(r => Expected(r.Key, r.Value))], await ReadAsync(reopened.Store, EmptyRoot));
        await AssertSoundAsync(reopened.Store, fixture);
    }

    // Page 1 holds the database header before its B-tree header: the root's content moves to a child below it and a
    // child's content that fits comes back up into it.
    [Fact]
    public async Task A_tree_rooted_on_page_1_grows_below_the_database_header()
    {
        FaultFileSystem fs = Fixture("empty.db");
        await using SqliteDatabase db = await OpenAsync(fs);
        var expected = new List<List<string>>();

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 1, None);
            for (long rowid = 1; rowid <= 400; rowid++)
            {
                string name = "t" + rowid;
                string sql = "CREATE TABLE " + name + "(x)" + new string(' ', (int)(rowid % 50));
                byte[] record = Record(Utf8("table"), Utf8(name), Utf8(name), SqliteValue.FromInt64(0), Utf8(sql));
                await cursor.InsertAsync(rowid * 7 % 401, record, None);
            }
            await AssertSoundAsync(tx, "empty.db");
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(400, (await ReadAsync(reopened.Store, 1)).Count);
        await AssertSoundAsync(reopened.Store, "empty.db");
        Assert.True(await DepthAsync(reopened.Store, 1) >= 2);
    }

    [Fact]
    public async Task Rows_inserted_between_the_rows_of_a_full_tree_read_back()
    {
        FaultFileSystem fs = Fixture("page-512.db");
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
        for (long rowid = 0; rowid < 1_000; rowid += 2)
            await cursor.InsertAsync(rowid, Row(rowid, "even " + rowid), None);

        for (long rowid = 1; rowid < 1_000; rowid += 2)
            await cursor.InsertAsync(rowid, Row(rowid, "odd " + rowid + new string('y', 40)), None);

        List<List<string>> rows = await ReadAsync(tx, EmptyRoot);
        Assert.Equal(1_000, rows.Count);
        Assert.Equal(Expected(1, "odd 1" + new string('y', 40)), rows[1]);
        await AssertSoundAsync(tx, "page-512.db");
    }

    private static async Task<int> DepthAsync(Darkraise.Data.Drivers.Sqlite.Pager.PageStore source, uint root)
    {
        int depth = 1;
        uint page = root;
        while (true)
        {
            var parsed = BTreePage.Parse(page, await source.GetPageAsync(page, None), source.UsableSize);
            if (parsed.IsLeaf)
                return depth;
            page = parsed.Child(0);
            depth++;
        }
    }
}

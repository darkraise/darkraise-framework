using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Reading.FixtureReadingTests;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// D9: trees created and dropped, sqlite_schema rows naming them written by the test, and the header's fields; in a new
// file and in fixtures, each passing the integrity check.
public sealed class TreeLifecycleTests
{
    [Fact]
    public async Task A_new_file_gets_page_1_a_table_and_an_index()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            uint table = await tx.CreateTableAsync(None);
            uint index = await tx.CreateIndexAsync(None);
            Assert.Equal(2u, table);
            Assert.Equal(3u, index);
            BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, None);
            await schema.InsertAsync(1, SchemaRow("table", "t", "t", table, "CREATE TABLE t(x)"), None);
            await schema.InsertAsync(2, SchemaRow("index", "t_x", "t", index, "CREATE INDEX t_x ON t(x)"), None);
            BTreeCursor rows = await BTreeCursor.OpenAsync(tx, table, None);
            BTreeCursor entries = await BTreeCursor.OpenAsync(tx, index, None);
            for (long rowid = 1; rowid <= 300; rowid++)
            {
                await rows.InsertAsync(rowid, Record(Utf8("value " + rowid)), None);
                await entries.InsertAsync(
                    Record(Utf8("value " + rowid), SqliteValue.FromInt64(rowid)),
                    IndexShape.Binary,
                    SqliteTextEncoding.Utf8,
                    None
                );
            }
            await tx.CommitAsync(None);
        }

        byte[] image = fs.ReadFile("db")!;
        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(image);
        Assert.Equal(image.Length, (int)reopened.Store.PageCount * 4096);
        Assert.Equal(4u, reopened.Store.Header.SchemaFormat);
        Assert.Equal(SqliteTextEncoding.Utf8, reopened.Store.Header.TextEncoding);
        Assert.Equal(2, (await ReadAsync(reopened.Store, 1)).Count);
        Assert.Equal(300, (await ReadAsync(reopened.Store, 2)).Count);
        IntegrityReport report = await IntegrityCheck.RunAsync(
            reopened.Store,
            new Dictionary<string, IndexShape> { ["t_x"] = IndexShape.Binary },
            None
        );
        Assert.True(report.IsSound, string.Join("\n", report.Problems));
    }

    // btree.c reads the first trunk's number only when the freelist counts pages; here it still names a table's root.
    [Fact]
    public async Task A_page_freed_onto_a_freelist_counted_empty_leaves_the_page_its_header_names_alone()
    {
        uint live = RootPages(SqliteFixtures.Entry("page-4096.db"))["empty"];
        byte[] image = SqliteFixtures.Bytes("page-4096.db");
        byte[] named = image.AsSpan((int)(live - 1) * 4096, 4096).ToArray();
        SqliteFixtures.WriteUInt32(image, 32, live);
        var fs = new FaultFileSystem();
        fs.AddFile("db", image);
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint freed = await tx.CreateTableAsync(None);

        await tx.DropTreeAsync(freed, None);

        Assert.Equal(named, await tx.GetPageAsync(live, None));
        DatabaseHeader header = await tx.ReadHeaderAsync(None);
        Assert.Equal((freed, 1u), (header.FirstFreelistTrunk, header.FreelistCount));
        await AssertSoundAsync(tx);
    }

    // overflow.db's table and its index hold overflow chains in both trees; with them dropped and their schema rows
    // deleted, every page but page 1 is on the freelist.
    [Fact]
    public async Task Dropped_trees_free_every_page_their_overflow_included()
    {
        FaultFileSystem fs = Fixture("overflow.db");
        await using SqliteDatabase db = await OpenAsync(fs);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            await tx.DropTreeAsync(3, None);
            await tx.DropTreeAsync(2, None);
            BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, None);
            while (await schema.FirstAsync(None))
                await schema.DeleteAsync(None);
            await AssertSoundAsync(tx, "overflow.db");
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(reopened.Store.PageCount - 1, reopened.Store.Header.FreelistCount);
        await AssertSoundAsync(reopened.Store, "overflow.db");
    }

    [Fact]
    public async Task A_new_tree_takes_a_freed_page()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("page-4096.db"));
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint pages = tx.PageCount;

        await tx.DropTreeAsync(4, None);
        uint root = await tx.CreateTableAsync(None);

        Assert.Equal(4u, root);
        Assert.Equal(pages, tx.PageCount);
        await AssertSoundAsync(tx);
    }

    [Fact]
    public async Task Sqlite_schema_cannot_be_dropped()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture());
        await using WriteTransaction tx = await db.BeginWriteAsync(None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tx.DropTreeAsync(1, None).AsTask());
        Assert.False(tx.IsRollbackOnly);
    }

    [Fact]
    public async Task Header_fields_are_written_and_read_back()
    {
        FaultFileSystem fs = Fixture();
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await tx.SetHeaderFieldAsync(HeaderField.SchemaCookie, 41, None);
            await tx.SetHeaderFieldAsync(HeaderField.UserVersion, 7, None);
            await tx.SetHeaderFieldAsync(HeaderField.ApplicationId, 0x0F0E0D0C, None);
            await tx.SetHeaderFieldAsync(HeaderField.DefaultCacheSize, 500, None);
            Assert.Equal(41u, (await tx.ReadHeaderAsync(None)).SchemaCookie);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                tx.SetHeaderFieldAsync(HeaderField.SchemaFormat, 5, None).AsTask()
            );
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                tx.SetHeaderFieldAsync(HeaderField.TextEncoding, 0, None).AsTask()
            );
            await tx.CommitAsync(None);
        }

        byte[] image = fs.ReadFile("db")!;
        DatabaseHeader header = DatabaseHeader.Parse(image);
        Assert.Equal(41u, header.SchemaCookie);
        Assert.Equal(7u, header.UserVersion);
        Assert.Equal(0x0F0E0D0Cu, header.ApplicationId);
        Assert.Equal(500u, SqliteFixtures.ReadUInt32(image, 48));
    }

    public static byte[] SchemaRow(string type, string name, string table, uint root, string sql) =>
        Record(Utf8(type), Utf8(name), Utf8(table), SqliteValue.FromInt64(root), Utf8(sql));
}

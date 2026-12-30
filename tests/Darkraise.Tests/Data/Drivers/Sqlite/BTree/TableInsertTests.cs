using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// Rows written into a table tree through a write transaction: the cursor reads them through the transaction before the
// commit, a reader sees them only after it, and the file passes the integrity check.
public sealed class TableInsertTests
{
    // page-4096.db's table "empty": a root leaf with no cell.
    private const uint EmptyRoot = 4;

    [Fact]
    public async Task Rows_read_back_in_rowid_order_through_the_transaction_and_after_the_commit()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        long[] rowids = [5, -3, 100, 0, long.MaxValue, long.MinValue];
        List<List<string>> expected = [.. rowids.Order().Select(r => Expected(r, "row " + r))];

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            foreach (long rowid in rowids)
                await cursor.InsertAsync(rowid, Row(rowid, "row " + rowid), None);

            Assert.Equal(expected, await ReadAsync(tx, EmptyRoot));
            await AssertSoundAsync(tx);
            using (ReadTransaction beside = await db.BeginReadAsync(None))
                Assert.Empty(await ReadAsync(beside, EmptyRoot));
            await tx.CommitAsync(None);
        }

        using (ReadTransaction read = await db.BeginReadAsync(None))
        {
            Assert.Equal(expected, await ReadAsync(read, EmptyRoot));
            await AssertSoundAsync(read);
        }
        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(expected, await ReadAsync(reopened.Store, EmptyRoot));
    }

    [Fact]
    public async Task A_rowid_inserted_again_replaces_its_row()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture());
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);

        await cursor.InsertAsync(1, Row(1, "first"), None);
        await cursor.InsertAsync(2, Row(2, "a much longer second row that takes more room"), None);
        await cursor.InsertAsync(2, Row(2, "short"), None);
        await cursor.InsertAsync(1, Row(1, "the first row again, longer than before"), None);

        Assert.Equal(
            [Expected(1, "the first row again, longer than before"), Expected(2, "short")],
            await ReadAsync(tx, EmptyRoot)
        );
        await AssertSoundAsync(tx);
    }

    [Fact]
    public async Task A_rollback_leaves_the_tree_as_it_was()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            await cursor.InsertAsync(1, Row(1, "gone"), None);
            await tx.RollbackAsync(None);
        }

        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Empty(await ReadAsync(read, EmptyRoot));
        Assert.Equal(before, fs.ReadFile("db"));
    }

    [Fact]
    public async Task A_cursor_over_a_read_transaction_refuses_an_insert()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture());
        using ReadTransaction read = await db.BeginReadAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(read, EmptyRoot, None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cursor.InsertAsync(1, Row(1, "x"), None).AsTask());
    }

    // 4,096-byte pages keep up to 4,061 payload bytes on the page; a 10,005-byte record keeps 1,821 and fills two
    // overflow pages of 4,092 bytes exactly, a 40,000-byte one keeps 3,172 and fills nine (fileformat2 §1.6).
    [Theory]
    [InlineData(4_061, 0)]
    [InlineData(4_062, 1)]
    [InlineData(10_005, 2)]
    [InlineData(40_000, 9)]
    public async Task A_large_record_writes_an_overflow_chain_that_reads_back(int recordSize, int overflowPages)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        byte[] record = BlobRecord(recordSize);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            uint pages = tx.PageCount;
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            await cursor.InsertAsync(7, record, None);

            Assert.Equal(pages + (uint)overflowPages, tx.PageCount);
            Assert.True(await cursor.SeekAsync(7, None));
            Assert.Equal(record, await PayloadAsync(cursor));
            await AssertSoundAsync(tx);
            await tx.CommitAsync(None);
        }

        using ReadTransaction read = await db.BeginReadAsync(None);
        BTreeCursor reader = await BTreeCursor.OpenAsync(read, EmptyRoot, None);
        Assert.True(await reader.SeekAsync(7, None));
        Assert.Equal(record, await PayloadAsync(reader));
        await AssertSoundAsync(read);
    }

    // A cache of two pages spills between the pages of the chain: each page is fetched again after a spill point.
    [Fact]
    public async Task A_long_overflow_chain_spills_between_its_pages_and_reads_back()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2));
        byte[] record = BlobRecord(60_000);

        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            await cursor.InsertAsync(1, record, None);
            await cursor.InsertAsync(2, Row(2, "after"), None);
            Assert.True(await cursor.SeekAsync(1, None));
            Assert.Equal(record, await PayloadAsync(cursor));
            await tx.CommitAsync(None);
        }

        // A commit alone syncs the journal three times; every spill adds its own syncs.
        Assert.True(fs.Trace.Count(op => op.Kind == FileOperationKind.Sync && op.Path == "db-journal") > 3);
        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        BTreeCursor reader = await BTreeCursor.OpenAsync(reopened.Store, EmptyRoot, None);
        Assert.True(await reader.SeekAsync(1, None));
        Assert.Equal(record, await PayloadAsync(reader));
        Assert.True(await reader.SeekAsync(2, None));
        await AssertSoundAsync(reopened.Store);
    }

    // The record is one blob column: a one-byte header size, the blob's serial type, then the blob.
    private static byte[] BlobRecord(int size)
    {
        int typeLength = Enumerable.Range(1, 3).First(t => Varint.Length(2L * (size - 1 - t) + 12) == t);
        byte[] bytes = new byte[size - 1 - typeLength];
        new Random(size).NextBytes(bytes);
        byte[] record = Record(SqliteValue.Blob(bytes));
        Assert.Equal(size, record.Length);
        return record;
    }

    private static async Task<byte[]> PayloadAsync(BTreeCursor cursor)
    {
        RecordView view = await cursor.ReadRecordAsync(None);
        return Record(SqliteValue.From(view, 0));
    }
}

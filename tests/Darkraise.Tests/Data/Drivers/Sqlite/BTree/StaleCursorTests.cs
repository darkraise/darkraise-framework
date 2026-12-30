using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// A cursor holds the pages it went through: once its tree changed by any other way, every use of its position is
// refused until it is positioned again, and nothing is changed by the refusal.
public sealed class StaleCursorTests
{
    private static readonly string Long = new('x', 9_000);

    [Fact]
    public async Task A_cursor_is_refused_after_another_cursor_changed_its_tree()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint root = await FilledAsync(tx);
        BTreeCursor held = await BTreeCursor.OpenAsync(tx, root, None);
        BTreeCursor other = await BTreeCursor.OpenAsync(tx, root, None);
        Assert.True(await held.SeekAsync(20, None));

        await other.InsertAsync(5, Row(5, "five"), None);

        await AssertRefusedAsync(held);
        Assert.False(tx.IsRollbackOnly);
        Assert.Equal([5L, 10L, 20L, 30L], await RowidsAsync(tx, root));
        Assert.True(await held.SeekAsync(20, None));
        Assert.Equal(Expected(20, Long)[1..], (await ReadAsync(tx, root))[2][1..]);

        Assert.True(await other.SeekAsync(30, None));
        await other.DeleteAsync(None);
        await AssertRefusedAsync(held);

        Assert.True(await held.SeekAsync(20, None));
        await held.DeleteAsync(None);
        Assert.Equal([5L, 10L], await RowidsAsync(tx, root));
    }

    [Fact]
    public async Task A_cursor_on_another_tree_keeps_its_position()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint root = await FilledAsync(tx);
        uint second = await tx.CreateTableAsync(None);
        BTreeCursor held = await BTreeCursor.OpenAsync(tx, root, None);
        Assert.True(await held.FirstAsync(None));
        var seen = new List<long>();
        BTreeCursor other = await BTreeCursor.OpenAsync(tx, second, None);
        do
        {
            seen.Add(held.Rowid);
            for (long rowid = 1; rowid <= 100; rowid++)
                await other.InsertAsync(1_000 * held.Rowid + rowid, Row(rowid, Long[..300]), None);
        } while (await held.NextAsync(None));

        Assert.Equal([10L, 20L, 30L], seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cursor_is_refused_after_its_savepoint_was_rolled_back_or_its_tree_dropped(bool drop)
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        uint root = await FilledAsync(tx);
        BTreeCursor held = await BTreeCursor.OpenAsync(tx, root, None);
        tx.Savepoint("s");
        await held.InsertAsync(15, Row(15, "fifteen"), None);
        Assert.True(await held.SeekAsync(15, None));

        if (drop)
            await tx.DropTreeAsync(root, None);
        else
            await tx.RollbackToAsync("s", None);

        await AssertRefusedAsync(held);
        if (!drop)
            Assert.False(await held.SeekAsync(15, None));
    }

    private static async Task<uint> FilledAsync(WriteTransaction tx)
    {
        uint root = await tx.CreateTableAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        await cursor.InsertAsync(10, Row(10, "ten"), None);
        await cursor.InsertAsync(20, Row(20, Long), None);
        await cursor.InsertAsync(30, Row(30, "thirty"), None);
        return root;
    }

    private static async Task AssertRefusedAsync(BTreeCursor cursor)
    {
        Assert.Throws<InvalidOperationException>(() => cursor.Rowid);
        Assert.Throws<InvalidOperationException>(() => cursor.CurrentCell);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await cursor.ReadRecordAsync(None));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await cursor.NextAsync(None));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await cursor.PreviousAsync(None));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await cursor.DeleteAsync(None));
    }

    private static async Task<List<long>> RowidsAsync(WriteTransaction tx, uint root)
    {
        var rowids = new List<long>();
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
            rowids.Add(cursor.Rowid);
        return rowids;
    }
}

using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Tests.Data.Drivers.Sqlite.BTree;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Reading.FixtureReadingTests;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// A5 on the write path: an insert into a leaf whose header overstates its free space, or whose cell pointers name a cell
// twice, fails as malformed before any row is lost, as SQLite's defragmentPage refuses it.
public sealed class MalformedWriteTests
{
    private const int PageSize = 4096;

    // A leaf of two rows, four bytes short of full: small inserts fit only if the fragment count is believed.
    [Theory]
    [InlineData(20, 1)]
    [InlineData(250, 150)]
    public async Task An_insert_into_a_page_that_overstates_its_fragments_is_refused(byte fragments, int size)
    {
        byte[] first = Cell(1, 72);
        byte[] second = Cell(2, 3_997);
        Assert.Equal(PageSize - 16, first.Length + second.Length);

        await AssertInsertRefusedAsync([first, second], [0, 1], fragments, size);
    }

    [Fact]
    public async Task An_insert_into_a_page_that_names_a_cell_twice_is_refused()
    {
        await AssertInsertRefusedAsync([Cell(1, 100), Cell(2, 2_970)], [0, 0, 1], fragments: 60, size: 1_000);
    }

    private static async Task AssertInsertRefusedAsync(byte[][] cells, int[] pointers, byte fragments, int size)
    {
        byte[] image = SqliteFixtures.Bytes("page-4096.db");
        uint root = RootPages(SqliteFixtures.Entry("page-4096.db"))["empty"];
        Leaf(image.AsSpan((int)(root - 1) * PageSize, PageSize), cells, pointers, fragments);
        var fs = new FaultFileSystem();
        fs.AddFile("db", image);
        await using (SqliteDatabase db = await OpenAsync(fs))
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);

            await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                await cursor.InsertAsync(3, Trees.Record(SqliteValue.Blob(new byte[size])), None)
            );

            Assert.True(tx.IsRollbackOnly);
        }
        Assert.Equal(image, fs.ReadFile("db"));
    }

    // A table leaf's cell: the payload's size, the rowid, and a record of one blob.
    private static byte[] Cell(byte rowid, int blob)
    {
        byte[] record = Trees.Record(SqliteValue.Blob(new byte[blob]));
        byte[] size =
            record.Length < 128 ? [(byte)record.Length] : [(byte)(0x80 | record.Length >> 7), (byte)(record.Length & 0x7F)];
        return [.. size, rowid, .. record];
    }

    private static void Leaf(Span<byte> page, byte[][] cells, int[] pointers, byte fragments)
    {
        page.Clear();
        int top = PageSize;
        var offsets = new int[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            top -= cells[i].Length;
            cells[i].CopyTo(page[top..]);
            offsets[i] = top;
        }
        page[0] = BTreePage.TableLeaf;
        BinaryPrimitives.WriteUInt16BigEndian(page[3..], (ushort)pointers.Length);
        BinaryPrimitives.WriteUInt16BigEndian(page[5..], (ushort)top);
        page[7] = fragments;
        for (int i = 0; i < pointers.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(page[(8 + 2 * i)..], (ushort)offsets[pointers[i]]);
    }
}

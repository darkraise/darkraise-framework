using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// D9, D10: entries inserted into and deleted from index trees, ordinary indexes of every collation and direction and a
// WITHOUT ROWID table; the tree holds exactly the model's entries in the shape's order and passes the integrity check,
// which verifies that order.
public sealed class IndexWriteTests
{
    public static TheoryData<string, string, int> Indexes =>
        new()
        {
            { "indexes.db", "i_binary", 1 },
            { "indexes.db", "i_nocase", 2 },
            { "indexes.db", "i_desc", 3 },
            { "indexes.db", "i_rtrim", 4 },
            { "indexes.db", "i_pair", 5 },
            { "page-512.db", "t_b", 6 },
            { "without-rowid.db", "kv", 7 },
        };

    [Theory]
    [MemberData(nameof(Indexes))]
    public async Task Inserted_and_deleted_entries_leave_the_model_in_order(string fixture, string index, int seed)
    {
        FaultFileSystem fs = Fixture(fixture);
        await using SqliteDatabase db = await OpenAsync(fs);
        IndexShape shape = SqliteFixtures.Shapes(fixture)[index];
        uint root = RootOf(fixture, index);
        var random = new Random(seed);

        List<byte[]> model;
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
            model = await EntriesAsync(cursor);
            int columns = RecordView.Parse(model[0], Limits).Count;
            for (int step = 0; step < 1_500; step++)
            {
                if (model.Count > 0 && random.Next(3) == 0)
                {
                    byte[] victim = model[random.Next(model.Count)];
                    Assert.True(await cursor.SeekAsync(RecordView.Parse(victim, Limits), shape, Utf8Encoding, None));
                    await cursor.DeleteAsync(None);
                    model.Remove(victim);
                }
                else
                {
                    byte[] key = RandomKey(random, columns, 1_000_000 + step);
                    await cursor.InsertAsync(key, shape, Utf8Encoding, None);
                    int at = model.FindIndex(e => Compare(e, key, shape) > 0);
                    model.Insert(at < 0 ? model.Count : at, key);
                }
            }
            Assert.Equal(model, await EntriesAsync(cursor));
            await AssertSoundAsync(tx, fixture);
            await tx.CommitAsync(None);
        }

        await using SqliteFixtures.Opened reopened = await SqliteFixtures.OpenAsync(fs.ReadFile("db")!);
        Assert.Equal(model, await EntriesAsync(await BTreeCursor.OpenAsync(reopened.Store, root, None)));
        await AssertSoundAsync(reopened.Store, fixture);
    }

    [Fact]
    public async Task Every_entry_deleted_leaves_an_empty_root_and_every_page_free()
    {
        FaultFileSystem fs = Fixture("indexes.db");
        await using SqliteDatabase db = await OpenAsync(fs);
        IndexShape shape = SqliteFixtures.Shapes("indexes.db")["i_binary"];
        uint root = RootOf("indexes.db", "i_binary");
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        var random = new Random(9);
        for (int i = 0; i < 600; i++)
            await cursor.InsertAsync(RandomKey(random, 2, 2_000_000 + i), shape, Utf8Encoding, None);

        while (await cursor.FirstAsync(None))
            await cursor.DeleteAsync(None);

        BTreePage page = BTreePage.Parse(root, await tx.GetPageAsync(root, None), tx.UsableSize);
        Assert.True(page.IsLeaf);
        Assert.Equal(0, page.CellCount);
        await AssertSoundAsync(tx, "indexes.db");
    }

    [Fact]
    public async Task An_entry_inserted_again_replaces_its_equal_entry()
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("indexes.db"));
        IndexShape shape = SqliteFixtures.Shapes("indexes.db")["i_nocase"];
        uint root = RootOf("indexes.db", "i_nocase");
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        int before = (await EntriesAsync(cursor)).Count;

        await cursor.InsertAsync(Record(Utf8("Replace Me"), SqliteValue.FromInt64(5_000_000)), shape, Utf8Encoding, None);
        await cursor.InsertAsync(Record(Utf8("REPLACE ME"), SqliteValue.FromInt64(5_000_000)), shape, Utf8Encoding, None);

        List<byte[]> entries = await EntriesAsync(cursor);
        Assert.Equal(before + 1, entries.Count);
        Assert.Contains(entries, e => e.SequenceEqual(Record(Utf8("REPLACE ME"), SqliteValue.FromInt64(5_000_000))));
        await AssertSoundAsync(tx, "indexes.db");
    }

    // An interior entry is replaced by the largest entry of its left subtree: deleting small interior entries whose
    // replacements are large overflows their pages, while the leaves they come from empty, so the leaf is balanced
    // under a parent holding an overflow cell, and the interior page after it.
    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    public async Task Small_interior_entries_replaced_by_large_ones_balance(int seed)
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("page-512.db"));
        IndexShape shape = SqliteFixtures.Shapes("page-512.db")["t_b"];
        uint root = RootOf("page-512.db", "t_b");
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        var random = new Random(seed);
        List<byte[]> model = await EntriesAsync(cursor);
        for (int i = 0; i < 1_500; i++)
        {
            char letter = (char)('a' + random.Next(26));
            string text = i % 4 == 0 ? new string(letter, random.Next(60, 100)) : letter.ToString();
            byte[] key = Record(Utf8(text), SqliteValue.FromInt64(3_000_000 + i));
            await cursor.InsertAsync(key, shape, Utf8Encoding, None);
            int at = model.FindIndex(e => Compare(e, key, shape) > 0);
            model.Insert(at < 0 ? model.Count : at, key);
        }

        for (int round = 0; round < 1_200 && model.Count > 0; round++)
        {
            byte[] victim;
            if (round % 3 == 0)
            {
                List<byte[]> interior = await InteriorEntriesAsync(tx, root);
                if (interior.Count == 0)
                    break;
                victim = interior[random.Next(interior.Count)];
            }
            else
            {
                victim = model[random.Next(model.Count)];
            }
            Assert.True(await cursor.SeekAsync(RecordView.Parse(victim, Limits), shape, Utf8Encoding, None));
            await cursor.DeleteAsync(None);
            model.RemoveAt(model.FindIndex(e => e.SequenceEqual(victim)));
        }

        Assert.Equal(model, await EntriesAsync(cursor));
        await AssertSoundAsync(tx, "page-512.db");
    }

    // A full root of 45 tiny dividers over leaves of one tiny entry, but for one leaf that ends with a large entry. The
    // divider after that leaf is deleted: the large entry replaces it and overflows the root. With 14 tiny entries the
    // leaf is left under a third full and is balanced under the overflowing root; with 40 it is not, and the root is
    // balanced alone.
    [Theory]
    [InlineData(14)]
    [InlineData(40)]
    public async Task An_interior_entry_replaced_by_a_larger_one_overflows_its_page(int tinyEntries)
    {
        await using SqliteDatabase db = await OpenAsync(Fixture("page-512.db"));
        uint root = RootOf("page-512.db", "t_b");
        IndexShape shape = IndexShape.Binary;
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, root, None);
        while (await cursor.FirstAsync(None))
            await cursor.DeleteAsync(None);

        const int Children = 46;
        const int Special = 5;
        long next = 2;
        var model = new List<byte[]>();
        var dividers = new List<byte[]>();
        var children = new uint[Children];
        byte[]? victim = null;
        for (int c = 0; c < Children; c++)
        {
            var cells = new List<byte[]>();
            int count = c == Special ? tinyEntries : 1;
            for (int e = 0; e < count; e++)
                cells.Add(LeafCell(Add(Record(SqliteValue.FromInt64(next++)))));
            if (c == Special)
                cells.Add(LeafCell(Add(Record(SqliteValue.FromInt64(next++), SqliteValue.Blob(new byte[88])))));
            children[c] = await Darkraise.Data.Drivers.Sqlite.Freelist.FreePages.AllocateAsync(tx, None);
            byte[] data = await tx.GetWritablePageAsync(children[c], None);
            PageEditor.Rebuild(children[c], data, tx.UsableSize, BTreePage.IndexLeaf, cells, 0, cells.Count, 0);
            if (c < Children - 1)
            {
                byte[] key = Add(Record(SqliteValue.FromInt64(next++)));
                if (c == Special)
                    victim = key;
                byte[] divider = new byte[4 + 1 + key.Length];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(divider, children[c]);
                divider[4] = (byte)key.Length;
                key.CopyTo(divider, 5);
                dividers.Add(divider);
            }
        }
        byte[] rootData = await tx.GetWritablePageAsync(root, None);
        BTreePage built = PageEditor.Rebuild(
            root,
            rootData,
            tx.UsableSize,
            BTreePage.IndexInterior,
            dividers,
            0,
            dividers.Count,
            children[^1]
        );
        Assert.True(new PageEditor(built).FreeSpace() < 90);
        await AssertSoundAsync(tx, "page-512.db");

        Assert.True(await cursor.SeekAsync(RecordView.Parse(victim!, Limits), shape, Utf8Encoding, None));
        await cursor.DeleteAsync(None);
        model.RemoveAll(e => e.SequenceEqual(victim!));

        Assert.Equal(model, await EntriesAsync(cursor));
        await AssertSoundAsync(tx, "page-512.db");

        byte[] Add(byte[] key)
        {
            model.Add(key);
            return key;
        }
    }

    // A local index leaf cell: the payload size, then the payload.
    private static byte[] LeafCell(byte[] key) => [(byte)key.Length, .. key];

    private static async Task<List<byte[]>> InteriorEntriesAsync(WriteTransaction source, uint root)
    {
        var entries = new List<byte[]>();
        var pending = new Stack<uint>([root]);
        while (pending.Count > 0)
        {
            var page = BTreePage.Parse(pending.Peek(), await source.GetPageAsync(pending.Pop(), None), source.UsableSize);
            if (page.IsLeaf)
                continue;
            for (int i = 0; i < page.CellCount; i++)
            {
                RecordView record = RecordView.Parse(await Payload.ReadAsync(source, page, page.ReadCell(i), None), Limits);
                entries.Add(Record([.. Enumerable.Range(0, record.Count).Select(c => SqliteValue.From(record, c))]));
                pending.Push(page.Child(i));
            }
            pending.Push(page.RightChild);
        }
        return entries;
    }

    private const SqliteTextEncoding Utf8Encoding = SqliteTextEncoding.Utf8;

    private static uint RootOf(string fixture, string name) =>
        (uint)
            SqliteFixtures
                .Entry(fixture)
                .GetProperty("schema")
                .EnumerateArray()
                .First(r => r.GetProperty("name").GetString() == name)
                .GetProperty("rootPage")
                .GetInt64();

    private static int Compare(byte[] left, byte[] right, IndexShape shape) =>
        RecordComparer.Compare(RecordView.Parse(left, Limits), RecordView.Parse(right, Limits), shape, Utf8Encoding);

    // Mixed text with case and trailing spaces, integers, reals, NULLs and the odd long value that overflows; the last
    // column is a unique integer, as an index entry's rowid is.
    private static byte[] RandomKey(Random random, int columns, long unique)
    {
        var values = new SqliteValue[columns];
        for (int i = 0; i < columns - 1; i++)
        {
            values[i] = random.Next(8) switch
            {
                0 => SqliteValue.Null,
                1 => SqliteValue.FromInt64(random.Next(-50, 50)),
                2 => SqliteValue.FromDouble(random.Next(-500, 500) / 8.0),
                3 => Utf8(new string('w', random.Next(300, 3_000))),
                _ => Utf8(Word(random)),
            };
        }
        values[columns - 1] = SqliteValue.FromInt64(unique);
        return Record(values);
    }

    private static string Word(Random random)
    {
        char[] letters = new char[random.Next(1, 12)];
        for (int i = 0; i < letters.Length; i++)
            letters[i] = (char)((random.Next(2) == 0 ? 'a' : 'A') + random.Next(4));
        return new string(letters) + new string(' ', random.Next(3));
    }

    private static async Task<List<byte[]>> EntriesAsync(BTreeCursor cursor)
    {
        var entries = new List<byte[]>();
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
        {
            RecordView record = await cursor.ReadRecordAsync(None);
            entries.Add(Record([.. Enumerable.Range(0, record.Count).Select(i => SqliteValue.From(record, i))]));
        }
        return entries;
    }
}

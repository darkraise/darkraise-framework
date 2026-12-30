using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using static Darkraise.Tests.Data.Drivers.Sqlite.Reading.FixtureReadingTests;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// A5, D11: every malformed path a test cuts into a fixture fails with DatabaseProtocolException only, or, inside the
// integrity check, is reported as a problem.
public sealed class MalformedFileTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(99)]
    public async Task A_truncated_header_is_refused(int length)
    {
        byte[] image = SqliteFixtures.Bytes("empty.db")[..length];
        if (length == 0)
        {
            await using var empty = await SqliteFixtures.OpenAsync(image);
            Assert.Equal(0u, empty.Store.PageCount);
            return;
        }

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => SqliteFixtures.OpenAsync(image));
    }

    [Theory]
    [InlineData(0, 0x53)] // the magic
    [InlineData(16, 0x03)] // a page size of 768
    [InlineData(20, 0xF0)] // reserved bytes leaving fewer than 480 usable
    [InlineData(21, 63)] // a payload fraction
    [InlineData(19, 3)] // an unknown read version
    [InlineData(47, 5)] // schema format 5
    [InlineData(59, 4)] // text encoding 4
    public async Task A_header_field_out_of_range_is_refused(int offset, byte value)
    {
        byte[] image = SqliteFixtures.Bytes("page-512.db");
        image[offset] = offset == 0 ? (byte)(image[0] ^ value) : value;

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => SqliteFixtures.OpenAsync(image));
    }

    [Fact]
    public async Task A_header_stating_more_pages_than_the_file_holds_is_refused()
    {
        byte[] image = SqliteFixtures.Bytes("page-4096.db");
        SqliteFixtures.WriteUInt32(image, 28, SqliteFixtures.ReadUInt32(image, 28) + 1);

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => SqliteFixtures.OpenAsync(image));
    }

    [Fact]
    public async Task A_stale_page_count_gives_way_to_the_file_size()
    {
        byte[] image = SqliteFixtures.Bytes("page-4096.db");
        SqliteFixtures.WriteUInt32(image, 28, 1_000_000);
        SqliteFixtures.WriteUInt32(image, 92, SqliteFixtures.ReadUInt32(image, 24) + 1);

        await using var opened = await SqliteFixtures.OpenAsync(image);

        Assert.Equal((uint)(image.Length / 4096), opened.Store.PageCount);
    }

    [Fact]
    public async Task A_root_page_past_the_end_is_refused()
    {
        await using var opened = await SqliteFixtures.OpenAsync("page-512.db");

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => BTreeCursor.OpenAsync(opened.Store, 1_000, None).AsTask());
    }

    [Fact]
    public async Task A_cell_pointer_past_its_page_is_refused_and_reported()
    {
        (byte[] image, uint leaf) = await WithFirstLeafAsync("page-512.db", "t");
        int pointers = (int)(leaf - 1) * 512 + 8;
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(pointers), 510);

        await AssertScanFailsAsync(image, "t");
        await AssertReportedAsync(image);
    }

    [Fact]
    public async Task A_cell_running_off_its_page_is_refused()
    {
        (byte[] image, uint leaf) = await WithFirstLeafAsync("page-512.db", "t");
        int pointer = (int)(leaf - 1) * 512 + 8;
        // A cell near the page's end declaring 400 local payload bytes.
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(pointer), 500);
        image[(int)(leaf - 1) * 512 + 500] = 0x83;
        image[(int)(leaf - 1) * 512 + 501] = 0x10;

        await AssertScanFailsAsync(image, "t");
    }

    [Fact]
    public async Task A_cycle_in_an_overflow_chain_is_refused_and_reported()
    {
        byte[] image = SqliteFixtures.Bytes("overflow.db");
        uint first;
        await using (var opened = await SqliteFixtures.OpenAsync(image))
            first = await FirstOverflowPageAsync(opened.Store, "overflow.db", "t", minimumPages: 3);
        SqliteFixtures.WriteUInt32(image, (int)(first - 1) * 1024, first);

        await AssertScanFailsAsync(image, "t", "overflow.db");
        await AssertReportedAsync(image, "overflow.db");
    }

    [Fact]
    public async Task An_overflow_chain_ending_early_is_refused()
    {
        byte[] image = SqliteFixtures.Bytes("overflow.db");
        uint first;
        await using (var opened = await SqliteFixtures.OpenAsync(image))
            first = await FirstOverflowPageAsync(opened.Store, "overflow.db", "t", minimumPages: 3);
        SqliteFixtures.WriteUInt32(image, (int)(first - 1) * 1024, 0);

        await AssertScanFailsAsync(image, "t", "overflow.db");
        await AssertReportedAsync(image, "overflow.db");
    }

    [Fact]
    public async Task An_overflow_chain_that_runs_on_past_its_payload_is_reported()
    {
        byte[] image = SqliteFixtures.Bytes("overflow.db");
        uint page;
        await using (var opened = await SqliteFixtures.OpenAsync(image))
            page = await FirstOverflowPageAsync(opened.Store, "overflow.db", "t", minimumPages: 3);
        while (SqliteFixtures.ReadUInt32(image, (int)(page - 1) * 1024) is var next and not 0)
            page = next;
        SqliteFixtures.WriteUInt32(image, (int)(page - 1) * 1024, 1);

        await AssertReportedAsync(image, "overflow.db");
    }

    // Three interior cells name one leaf, whose fifty cell pointers name one row with a 40-page overflow chain: read once
    // for each pointer, the schema would cost 150 times the chain.
    [Fact]
    public async Task A_schema_whose_rows_share_one_chain_costs_the_check_no_more_than_the_file()
    {
        byte[] image = SharedSchemaChain(chain: 40, parents: 3, pointers: 50);
        await using var opened = await SqliteFixtures.OpenAsync(image);
        long before = GC.GetAllocatedBytesForCurrentThread();

        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, new Dictionary<string, IndexShape>(), None);

        Assert.False(report.IsSound);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);
    }

    [Fact]
    public async Task A_cancelled_check_stops_with_every_page_in_the_cache()
    {
        await using var opened = await SqliteFixtures.OpenAsync("overflow.db");
        await IntegrityCheck.RunAsync(opened.Store, SqliteFixtures.Shapes("overflow.db"), None);
        uint root = RootPages(SqliteFixtures.Entry("overflow.db"))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);
        Assert.True(await cursor.SeekAsync(7, None));
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await IntegrityCheck.RunAsync(opened.Store, SqliteFixtures.Shapes("overflow.db"), cancelled)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cursor.ReadRecordAsync(cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cursor.FirstAsync(cancelled));
    }

    [Fact]
    public async Task A_cycle_in_a_tree_is_refused_at_the_depth_limit_and_reported()
    {
        byte[] image = SqliteFixtures.Bytes("page-512.db");
        uint root = RootPages(SqliteFixtures.Entry("page-512.db"))["t"];
        int header = (int)(root - 1) * 512;
        Assert.Equal(BTreePage.TableInterior, image[header]);
        // The root's right child is the root itself.
        SqliteFixtures.WriteUInt32(image, header + 8, root);

        await using var opened = await SqliteFixtures.OpenAsync(image);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);
        var error = await Assert.ThrowsAsync<DatabaseProtocolException>(() => cursor.LastAsync(None).AsTask());
        Assert.Contains("deeper than 20", error.Message, StringComparison.Ordinal);
        await AssertReportedAsync(image);
    }

    [Fact]
    public async Task A_page_shared_by_two_parents_is_reported()
    {
        byte[] image = SqliteFixtures.Bytes("page-512.db");
        uint root = RootPages(SqliteFixtures.Entry("page-512.db"))["t"];
        int header = (int)(root - 1) * 512;
        await using (var opened = await SqliteFixtures.OpenAsync(image))
        {
            // Every child of the root points at its first child, so a forward scan enters that page once per cell.
            var page = BTreePage.Parse(root, await opened.Store.GetPageAsync(root, None), 512);
            uint firstChild = page.Child(0);
            for (int i = 1; i < page.CellCount; i++)
                SqliteFixtures.WriteUInt32(image, header + page.CellOffset(i), firstChild);
            SqliteFixtures.WriteUInt32(image, header + 8, firstChild);
        }

        await using var cut = await SqliteFixtures.OpenAsync(image);
        IntegrityReport report = await IntegrityCheck.RunAsync(cut.Store, SqliteFixtures.Shapes("page-512.db"), None);
        Assert.Contains(report.Problems, p => p.Contains("used twice", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cycle_in_the_freelist_is_reported()
    {
        byte[] image = SqliteFixtures.Bytes("freelist.db");
        uint trunk = SqliteFixtures.ReadUInt32(image, 32);
        SqliteFixtures.WriteUInt32(image, (int)(trunk - 1) * 512, trunk);

        await AssertReportedAsync(image, "freelist.db");
    }

    [Fact]
    public async Task A_freelist_trunk_with_too_many_leaves_is_reported()
    {
        byte[] image = SqliteFixtures.Bytes("freelist.db");
        uint trunk = SqliteFixtures.ReadUInt32(image, 32);
        SqliteFixtures.WriteUInt32(image, (int)(trunk - 1) * 512 + 4, 127);

        await AssertReportedAsync(image, "freelist.db");
    }

    [Fact]
    public async Task A_row_larger_than_the_limit_is_refused_before_it_is_read()
    {
        var options = new PagerOptions { Limits = new DatabaseLimits { MaxRowBytes = 50_000 } };
        await using var opened = await SqliteFixtures.OpenAsync(SqliteFixtures.Bytes("overflow.db"), options);
        uint root = RootPages(SqliteFixtures.Entry("overflow.db"))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);

        Assert.True(await cursor.SeekAsync(7, None));
        Assert.True(cursor.CurrentCell.PayloadSize > 100_000);
        var error = await Assert.ThrowsAsync<DatabaseProtocolException>(() => cursor.ReadRecordAsync(None).AsTask());
        Assert.Contains("larger than the configured limit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_value_larger_than_the_limit_is_refused()
    {
        var options = new PagerOptions { Limits = new DatabaseLimits { MaxFieldBytes = 1_000 } };
        await using var opened = await SqliteFixtures.OpenAsync(SqliteFixtures.Bytes("overflow.db"), options);
        uint root = RootPages(SqliteFixtures.Entry("overflow.db"))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);

        Assert.True(await cursor.SeekAsync(5, None));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => cursor.ReadRecordAsync(None).AsTask());
    }

    [Theory]
    [InlineData(new byte[] { 0x05 })] // a header size past the record
    [InlineData(new byte[] { 0x02, 0x0A })] // serial type 10
    [InlineData(new byte[] { 0x02, 0x06, 0x01 })] // an eight-byte integer in one byte
    [InlineData(new byte[] { 0x03, 0x81 })] // a serial type varint cut by the header's end
    [InlineData(new byte[] { 0x00 })] // a header size smaller than its own varint
    public void A_malformed_record_is_refused(byte[] payload)
    {
        Assert.Throws<DatabaseProtocolException>(() => RecordView.Parse(payload, new DatabaseLimits()));
    }

    [Fact]
    public void A_record_header_over_SQLite_s_limit_is_refused()
    {
        byte[] payload = new byte[RecordView.MaxHeaderBytes + 10];
        // A header size of 98,308 as a three-byte varint, the rest serial type 0.
        payload[0] = 0x86;
        payload[1] = 0x80;
        payload[2] = 0x04;

        Assert.Throws<DatabaseProtocolException>(() => RecordView.Parse(payload, new DatabaseLimits()));
    }

    // A seeded sweep of flipped bytes through every reader: open, the walk of every tree and record, the integrity check.
    [Theory]
    [InlineData("page-512.db")]
    [InlineData("overflow.db")]
    [InlineData("freelist.db")]
    [InlineData("indexes.db")]
    [InlineData("without-rowid.db")]
    [InlineData("auto-vacuum.db")]
    [InlineData("utf16le.db")]
    public async Task Flipped_bytes_fail_only_as_malformed(string name)
    {
        byte[] original = SqliteFixtures.Bytes(name);
        var random = new Random(name.Length * 7919);
        var shapes = SqliteFixtures.Shapes(name);
        var options = new PagerOptions
        {
            Limits = new DatabaseLimits { MaxRowBytes = 1 << 20, MaxFieldBytes = 1 << 20 },
        };
        for (int round = 0; round < 150; round++)
        {
            byte[] image = (byte[])original.Clone();
            int flips = 1 + random.Next(8);
            for (int i = 0; i < flips; i++)
            {
                // Mostly in the first pages, where headers, roots and the schema live.
                int offset = random.Next(2) == 0 ? random.Next(Math.Min(image.Length, 4096)) : random.Next(image.Length);
                image[offset] = (byte)random.Next(256);
            }
            try
            {
                await using var opened = await SqliteFixtures.OpenAsync(image, options);
                await WalkEverythingAsync(opened.Store);
                await IntegrityCheck.RunAsync(opened.Store, shapes, None);
            }
            catch (DatabaseProtocolException) { }
        }
    }

    // Page 1, an interior sqlite_schema root, reaches page 2 through every cell; every cell pointer of page 2 names one
    // cell, a schema row whose name lies on one overflow chain.
    private static byte[] SharedSchemaChain(int chain, int parents, int pointers)
    {
        const int Page = 512;
        const int Local = 39;
        int payload = Local + 508 * chain;
        int text = payload - 9;
        byte[] name = Varint3(2 * text + 13);
        byte[] record = [8, 0, .. name, 0, 1, 0, .. Enumerable.Repeat((byte)'n', text), 5];
        byte[] image = new byte[(2 + chain) * Page];
        SqliteFixtures.Bytes("empty.db").AsSpan(0, 100).CopyTo(image);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(16), Page);
        image[20] = 0;
        SqliteFixtures.WriteUInt32(image, 28, (uint)(2 + chain));
        SqliteFixtures.WriteUInt32(image, 92, SqliteFixtures.ReadUInt32(image, 24));
        Fill(image.AsSpan(100, Page - 100), 100, BTreePage.TableInterior, [0, 0, 0, 2, 1], parents);
        SqliteFixtures.WriteUInt32(image, 108, 2);
        Fill(
            image.AsSpan(Page, Page),
            0,
            BTreePage.TableLeaf,
            [.. Varint3(payload), 1, .. record[..Local], 0, 0, 0, 3],
            pointers
        );
        for (int i = 0; i < chain; i++)
        {
            int at = (2 + i) * Page;
            SqliteFixtures.WriteUInt32(image, at, i + 1 < chain ? (uint)(4 + i) : 0);
            record.AsSpan(Local + 508 * i, 508).CopyTo(image.AsSpan(at + 4));
        }
        return image;

        static byte[] Varint3(int value) => [(byte)(0x80 | value >> 14), (byte)(0x80 | value >> 7), (byte)(value & 0x7F)];

        static void Fill(Span<byte> page, int skipped, byte type, byte[] cell, int count)
        {
            int at = page.Length - cell.Length;
            cell.CopyTo(page[at..]);
            page[0] = type;
            BinaryPrimitives.WriteUInt16BigEndian(page[3..], (ushort)count);
            BinaryPrimitives.WriteUInt16BigEndian(page[5..], (ushort)(at + skipped));
            int first = type == BTreePage.TableInterior ? 12 : 8;
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteUInt16BigEndian(page[(first + 2 * i)..], (ushort)(at + skipped));
        }
    }

    internal static async Task WalkEverythingAsync(PageStore store)
    {
        var roots = new List<uint> { 1 };
        BTreeCursor schema = await BTreeCursor.OpenAsync(store, 1, None);
        if (schema.IsTable)
        {
            for (bool more = await schema.FirstAsync(None); more; more = await schema.NextAsync(None))
            {
                RecordView row = await schema.ReadRecordAsync(None);
                if (row.Count > 3 && row.Kind(3) == SqliteValueKind.Integer && row.GetInt64(3) is > 1 and <= uint.MaxValue)
                    roots.Add((uint)row.GetInt64(3));
            }
        }
        foreach (uint root in roots)
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(store, root, None);
            for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
            {
                RecordView record = await cursor.ReadRecordAsync(None);
                for (int i = 0; i < record.Count; i++)
                    _ = SqliteFixtures.Value(record, i, store.Header.TextEncoding);
            }
            for (bool more = await cursor.LastAsync(None); more; more = await cursor.PreviousAsync(None)) { }
        }
    }

    private static async Task<(byte[] Image, uint Leaf)> WithFirstLeafAsync(string name, string table)
    {
        byte[] image = SqliteFixtures.Bytes(name);
        await using var opened = await SqliteFixtures.OpenAsync(image);
        uint root = RootPages(SqliteFixtures.Entry(name))[table];
        uint page = root;
        while (true)
        {
            var parsed = BTreePage.Parse(page, await opened.Store.GetPageAsync(page, None), opened.Store.UsableSize);
            if (parsed.IsLeaf)
                return (image, page);
            page = parsed.Child(0);
        }
    }

    private static async Task<uint> FirstOverflowPageAsync(PageStore store, string name, string table, int minimumPages)
    {
        BTreeCursor cursor = await BTreeCursor.OpenAsync(store, RootPages(SqliteFixtures.Entry(name))[table], None);
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
        {
            Cell cell = cursor.CurrentCell;
            if (Payload.OverflowPages(cell, store.UsableSize) >= minimumPages)
                return cell.OverflowPage;
        }
        throw new InvalidOperationException("no such overflow chain");
    }

    private static async Task AssertScanFailsAsync(byte[] image, string table, string name = "page-512.db")
    {
        await using var opened = await SqliteFixtures.OpenAsync(image);
        uint root = RootPages(SqliteFixtures.Entry(name))[table];
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => SqliteFixtures.ReadTreeAsync(opened.Store, root, 0));
    }

    private static async Task AssertReportedAsync(byte[] image, string name = "page-512.db")
    {
        await using var opened = await SqliteFixtures.OpenAsync(image);
        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, SqliteFixtures.Shapes(name), None);
        Assert.False(report.IsSound);
    }

    // 1 TiB at 512 bytes, which a sparse file reaches.
    [Fact]
    public async Task The_integrity_check_takes_more_pages_than_an_int_counts()
    {
        await using var opened = await SqliteFixtures.OpenAsync("page-512.db");
        uint real = opened.Store.PageCount;

        var report = await IntegrityCheck.RunAsync(
            new Stretched(opened.Store, int.MaxValue),
            SqliteFixtures.Shapes("page-512.db"),
            None
        );

        Assert.Equal(
            Enumerable.Range((int)real + 1, IntegrityCheck.MaxProblems).Select(page => $"page {page} is never used"),
            report.Problems
        );
    }

    private sealed class Stretched(IPageSource source, uint pageCount) : IPageSource
    {
        public uint PageCount => pageCount;

        public int UsableSize => source.UsableSize;

        public DatabaseLimits Limits => source.Limits;

        public uint LockBytePage => source.LockBytePage;

        public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken) =>
            source.GetPageAsync(number, cancellationToken);
    }
}

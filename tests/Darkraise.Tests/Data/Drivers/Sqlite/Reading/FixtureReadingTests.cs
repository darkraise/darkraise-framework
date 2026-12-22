using System.Text.Json;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Reading;

// A1, phase 2: every fixture reads cell for cell as fixtures.json says Python read it, and passes the integrity check.
public sealed class FixtureReadingTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    public static TheoryData<string> Fixtures => SqliteFixtures.All;

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task The_header_reads_as_python_read_it(string name)
    {
        JsonElement entry = SqliteFixtures.Entry(name);
        await using var opened = await SqliteFixtures.OpenAsync(name);
        DatabaseHeader header = opened.Store.Header;

        Assert.Equal(entry.GetProperty("pageSize").GetInt32(), header.PageSize);
        Assert.Equal(entry.GetProperty("reservedBytes").GetInt32(), header.ReservedBytes);
        Assert.Equal(entry.GetProperty("schemaFormat").GetUInt32(), header.SchemaFormat);
        Assert.Equal(entry.GetProperty("autoVacuum").GetBoolean(), header.IsAutoVacuum);
        Assert.Equal(entry.GetProperty("pageCount").GetUInt32(), opened.Store.PageCount);
        Assert.Equal(entry.GetProperty("freelistCount").GetUInt32(), header.FreelistCount);
        string encoding = entry.GetProperty("encoding").GetString()!;
        var expected = encoding switch
        {
            "UTF-16le" => SqliteTextEncoding.Utf16Le,
            "UTF-16be" => SqliteTextEncoding.Utf16Be,
            _ => SqliteTextEncoding.Utf8,
        };
        Assert.Equal(expected, header.TextEncoding);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task The_schema_rows_read_as_python_read_them(string name)
    {
        JsonElement entry = SqliteFixtures.Entry(name);
        await using var opened = await SqliteFixtures.OpenAsync(name);
        var expected = entry
            .GetProperty("schema")
            .EnumerateArray()
            .Select(r =>
                $"{r.GetProperty("type").GetString()}|{r.GetProperty("name").GetString()}|{r.GetProperty("table").GetString()}|{r.GetProperty("rootPage").GetInt64()}|{r.GetProperty("sql").GetString()}"
            )
            .ToList();

        var actual = new List<string>();
        var encoding = opened.Store.Header.TextEncoding;
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, 1, None);
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
        {
            RecordView row = await cursor.ReadRecordAsync(None);
            string Text(int i) => row.Kind(i) == SqliteValueKind.Null ? "" : SqliteFixtures.Decode(row.Bytes(i), encoding);
            actual.Add($"{Text(0)}|{Text(1)}|{Text(2)}|{row.GetInt64(3)}|{Text(4)}");
        }

        Assert.Equal(expected, actual);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Every_table_reads_cell_for_cell(string name)
    {
        JsonElement entry = SqliteFixtures.Entry(name);
        await using var opened = await SqliteFixtures.OpenAsync(name);
        Dictionary<string, uint> roots = RootPages(entry);

        foreach (JsonProperty table in entry.GetProperty("tables").EnumerateObject())
        {
            JsonElement alias = table.Value.GetProperty("rowidAlias");
            int? rowidAlias = alias.ValueKind == JsonValueKind.Null ? null : alias.GetInt32();
            var actual = await SqliteFixtures.ReadTreeAsync(opened.Store, roots[table.Name], rowidAlias);
            Assert.Equal(SqliteFixtures.Expected(table.Value.GetProperty("rows")), actual);
        }
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Index_entries_read_in_python_s_order(string name)
    {
        JsonElement entry = SqliteFixtures.Entry(name);
        if (!entry.TryGetProperty("indexEntries", out JsonElement indexes))
            return;
        await using var opened = await SqliteFixtures.OpenAsync(name);
        Dictionary<string, uint> roots = RootPages(entry);

        foreach (JsonProperty index in indexes.EnumerateObject())
        {
            var actual = await SqliteFixtures.ReadTreeAsync(opened.Store, roots[index.Name]);
            Assert.Equal(SqliteFixtures.Expected(index.Value), actual);
        }
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Every_fixture_passes_the_integrity_check_with_its_index_shapes(string name)
    {
        JsonElement entry = SqliteFixtures.Entry(name);
        await using var opened = await SqliteFixtures.OpenAsync(name);
        Dictionary<string, IndexShape> shapes = SqliteFixtures.Shapes(name);

        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, shapes, None);

        Assert.Empty(report.Problems);
        var indexTrees = new List<string>();
        foreach (JsonElement row in entry.GetProperty("schema").EnumerateArray())
        {
            string rowName = row.GetProperty("name").GetString()!;
            bool isIndex =
                row.GetProperty("type").GetString() == "index"
                || row.GetProperty("sql").GetString()!.Contains("WITHOUT ROWID", StringComparison.OrdinalIgnoreCase);
            if (isIndex && !shapes.ContainsKey(rowName) && row.GetProperty("rootPage").GetInt64() != 0)
                indexTrees.Add(rowName);
        }
        Assert.Equal(indexTrees, report.UncheckedIndexes);
    }

    [Fact]
    public async Task An_index_told_no_shape_is_listed_unchecked_never_sound_by_default()
    {
        await using var opened = await SqliteFixtures.OpenAsync("indexes.db");

        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, new Dictionary<string, IndexShape>(), None);

        Assert.Empty(report.Problems);
        Assert.Equal(["i_binary", "i_nocase", "i_desc", "i_rtrim", "i_pair"], report.UncheckedIndexes);
    }

    [Fact]
    public async Task An_index_checked_against_the_wrong_shape_is_out_of_order()
    {
        await using var opened = await SqliteFixtures.OpenAsync("indexes.db");
        var wrong = new Dictionary<string, IndexShape>
        {
            ["i_desc"] = new([new IndexColumn(SqliteCollation.Binary, Descending: false)]),
            ["i_nocase"] = IndexShape.Binary,
        };

        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, wrong, None);

        Assert.Contains(report.Problems, p => p.StartsWith("i_desc: an entry", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.StartsWith("i_nocase: an entry", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("page-512.db")]
    [InlineData("page-65536.db")]
    [InlineData("overflow.db")]
    public async Task A_table_reads_backwards_as_it_reads_forwards(string name)
    {
        await using var opened = await SqliteFixtures.OpenAsync(name);
        uint root = RootPages(SqliteFixtures.Entry(name))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);
        var forward = new List<long>();
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
            forward.Add(cursor.Rowid);
        var backward = new List<long>();
        for (bool more = await cursor.LastAsync(None); more; more = await cursor.PreviousAsync(None))
            backward.Add(cursor.Rowid);

        backward.Reverse();
        Assert.Equal(forward, backward);
        Assert.True(forward.Count > 1);
    }

    [Fact]
    public async Task An_index_reads_backwards_through_its_interior_entries()
    {
        await using var opened = await SqliteFixtures.OpenAsync("indexes.db");
        uint root = RootPages(SqliteFixtures.Entry("indexes.db"))["i_pair"];
        var forward = await SqliteFixtures.ReadTreeAsync(opened.Store, root);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);
        var backward = new List<List<string>>();
        for (bool more = await cursor.LastAsync(None); more; more = await cursor.PreviousAsync(None))
        {
            RecordView record = await cursor.ReadRecordAsync(None);
            backward.Add([
                .. Enumerable
                    .Range(0, record.Count)
                    .Select(i => SqliteFixtures.Value(record, i, opened.Store.Header.TextEncoding)),
            ]);
        }

        backward.Reverse();
        Assert.Equal(forward, backward);
    }

    [Fact]
    public async Task A_rowid_seek_finds_each_row_and_lands_after_a_missing_one()
    {
        await using var opened = await SqliteFixtures.OpenAsync("page-512.db");
        uint root = RootPages(SqliteFixtures.Entry("page-512.db"))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);
        var rowids = new List<long>();
        for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
            rowids.Add(cursor.Rowid);

        foreach (long rowid in rowids)
        {
            Assert.True(await cursor.SeekAsync(rowid, None));
            Assert.Equal(rowid, cursor.Rowid);
        }
        // The fixture's rowids step by three between its extremes.
        Assert.False(await cursor.SeekAsync(4, None));
        Assert.Equal(6, cursor.Rowid);
        Assert.False(await cursor.SeekAsync(long.MaxValue - 1, None));
        Assert.Equal(long.MaxValue, cursor.Rowid);
        Assert.True(await cursor.SeekAsync(long.MinValue, None));
        Assert.Equal(long.MinValue, cursor.Rowid);
        Assert.True(await cursor.NextAsync(None));
        Assert.Equal(3, cursor.Rowid);
    }

    [Fact]
    public async Task A_rowid_seek_past_the_largest_leaves_the_cursor_invalid()
    {
        await using var opened = await SqliteFixtures.OpenAsync("overflow.db");
        uint root = RootPages(SqliteFixtures.Entry("overflow.db"))["t"];
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, root, None);

        Assert.False(await cursor.SeekAsync(11, None));
        Assert.False(cursor.IsValid);
    }

    [Theory]
    [InlineData("indexes.db", "i_binary")]
    [InlineData("indexes.db", "i_nocase")]
    [InlineData("indexes.db", "i_desc")]
    [InlineData("indexes.db", "i_rtrim")]
    [InlineData("indexes.db", "i_pair")]
    [InlineData("without-rowid.db", "kv")]
    [InlineData("utf16be.db", "t_s")]
    [InlineData("overflow.db", "t_tag")]
    public async Task A_key_seek_finds_every_entry_of_an_index(string name, string index)
    {
        await using var opened = await SqliteFixtures.OpenAsync(name);
        uint root = RootPages(SqliteFixtures.Entry(name))[index];
        IndexShape shape = SqliteFixtures.Shapes(name)[index];
        var encoding = opened.Store.Header.TextEncoding;
        BTreeCursor scan = await BTreeCursor.OpenAsync(opened.Store, root, None);
        BTreeCursor seek = await BTreeCursor.OpenAsync(opened.Store, root, None);
        int count = 0;

        for (bool more = await scan.FirstAsync(None); more; more = await scan.NextAsync(None))
        {
            RecordView key = await scan.ReadRecordAsync(None);
            Assert.True(await seek.SeekAsync(key, shape, encoding, None));
            RecordView found = await seek.ReadRecordAsync(None);
            Assert.Equal(0, RecordComparer.Compare(key, found, shape, encoding));
            Assert.Equal(key.Count, found.Count);
            count++;
        }

        Assert.True(count > 1);
    }

    [Fact]
    public async Task A_zero_length_file_is_a_database_with_an_empty_schema()
    {
        await using var opened = await SqliteFixtures.OpenAsync([]);

        Assert.Equal(0u, opened.Store.PageCount);
        BTreeCursor cursor = await BTreeCursor.OpenAsync(opened.Store, 1, None);
        Assert.True(cursor.IsTable);
        Assert.False(await cursor.FirstAsync(None));
        Assert.True((await IntegrityCheck.RunAsync(opened.Store, new Dictionary<string, IndexShape>(), None)).IsSound);
    }

    [Fact]
    public async Task The_page_cache_holds_no_more_pages_than_its_bound()
    {
        await using var opened = await SqliteFixtures.OpenAsync(
            SqliteFixtures.Bytes("freelist.db"),
            new PagerOptions { PageCachePages = 8 }
        );

        IntegrityReport report = await IntegrityCheck.RunAsync(opened.Store, new Dictionary<string, IndexShape>(), None);

        Assert.True(report.IsSound);
        Assert.True(opened.Store.CachedPages <= 8);
    }

    internal static Dictionary<string, uint> RootPages(JsonElement entry) =>
        entry
            .GetProperty("schema")
            .EnumerateArray()
            .Where(r => r.GetProperty("rootPage").GetInt64() != 0)
            .ToDictionary(r => r.GetProperty("name").GetString()!, r => (uint)r.GetProperty("rootPage").GetInt64());
}

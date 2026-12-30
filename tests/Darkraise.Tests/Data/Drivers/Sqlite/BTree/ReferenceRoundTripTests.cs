using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// A2: files the engine writes in each rollback journal mode and in WAL mode (no journal mode given), at 512, 4,096 and 65,536-byte pages, with
// overflow, a tree deleted down to empty, freelist reuse, a BINARY and a NOCASE DESC index over names of mixed case, with
// prefixes, NULs and letters outside ASCII, a WITHOUT ROWID table and savepoints
// rolled back and released, pass the reference sqlite3's integrity check and read back as written; the engine then
// reads what sqlite3 writes into them.
[Trait("Category", ReferenceSqlite.Category)]
public sealed class ReferenceRoundTripTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly IndexShape NameShape = new([new IndexColumn(SqliteCollation.NoCase, true)]);

    private static readonly IndexShape KvShape = new([
        new IndexColumn(SqliteCollation.NoCase, false),
        new IndexColumn(SqliteCollation.Binary, true),
    ]);

    private static readonly Dictionary<string, IndexShape> Shapes = new()
    {
        ["t_b"] = NameShape,
        ["t_bin"] = IndexShape.Binary,
        ["kv"] = KvShape,
    };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-btree-" + Guid.NewGuid().ToString("N"));

    public ReferenceRoundTripTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(512, (int)JournalMode.Truncate)]
    [InlineData(512, (int)JournalMode.Persist)]
    [InlineData(512, (int)JournalMode.Delete)]
    [InlineData(512, null)]
    [InlineData(4_096, (int)JournalMode.Truncate)]
    [InlineData(4_096, (int)JournalMode.Persist)]
    [InlineData(4_096, (int)JournalMode.Delete)]
    [InlineData(4_096, null)]
    [InlineData(65_536, (int)JournalMode.Truncate)]
    [InlineData(65_536, (int)JournalMode.Persist)]
    [InlineData(65_536, (int)JournalMode.Delete)]
    [InlineData(65_536, null)]
    public async Task Files_the_engine_writes_pass_the_reference_and_read_back_both_ways(int pageSize, int? modeValue)
    {
        string executable = ReferenceSqlite.Executable;
        Assert.False(string.IsNullOrEmpty(executable));
        string path = Path.Combine(_folder, "engine.db");
        var options = new SqliteEngineOptions { NewPageSize = pageSize, JournalMode = (JournalMode)(modeValue ?? 0) };
        var model = new Model(pageSize);

        await using (SqliteDatabase db = await SqliteDatabase.OpenAsync(path, options, None))
        {
            if (modeValue is null)
                await db.SwitchToWalAsync(None);
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                await model.CreateAsync(tx);
                for (long a = 1; a <= 400; a++)
                    await model.InsertAsync(tx, a);
                for (int k = 0; k < 300; k++)
                    await model.InsertKvAsync(tx, k);
                await model.FillAndEmptyAsync(tx, 200);

                tx.Savepoint("undone");
                for (long a = 401; a <= 450; a++)
                    await model.InsertAsync(tx, a, keep: false);
                await tx.RollbackToAsync("undone", None);
                tx.Release("undone");
                tx.Savepoint("kept");
                for (long a = 451; a <= 480; a++)
                    await model.InsertAsync(tx, a);
                tx.Release("kept");
                await tx.CommitAsync(None);
            }
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                for (long a = 2; a <= 400; a += 2)
                    await model.DeleteAsync(tx, a);
                await tx.CommitAsync(None);
            }
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                uint pages = tx.PageCount;
                for (long a = 1_001; a <= 1_100; a++)
                    await model.InsertAsync(tx, a);
                Assert.Equal(pages, tx.PageCount);
                await tx.CommitAsync(None);
            }
        }

        Assert.Equal("ok", Sql(path, "PRAGMA integrity_check;"));
        Assert.Equal(modeValue is null ? "wal" : "delete", Sql(path, "PRAGMA journal_mode;"));
        Assert.Equal(model.Totals(), Sql(path, "SELECT count(*), total(length(c)), sum(a) FROM t;"));
        Assert.Equal(model.FirstNames(5), Sql(path, "SELECT b FROM t ORDER BY b COLLATE NOCASE DESC, a LIMIT 5;"));
        Assert.Equal(
            model.BinaryOrder(),
            Sql(path, "SELECT group_concat(a) FROM (SELECT a FROM t INDEXED BY t_bin ORDER BY b, a);")
        );
        Assert.Equal(model.FirstKeys(5), Sql(path, "SELECT k || ':' || n FROM kv LIMIT 5;"));
        Assert.Equal("0", Sql(path, "SELECT count(*) FROM e;"));

        Sql(path, "INSERT INTO t(b, c) VALUES ('Written By Sqlite', zeroblob(5000)); INSERT INTO kv VALUES ('zzz', 7, 'n');");

        await using (SqliteDatabase db = await SqliteDatabase.OpenAsync(path, options, None))
        using (ReadTransaction read = await db.BeginReadAsync(None))
        {
            Assert.Equal(modeValue is null, db.Engine.IsWal);
            IntegrityReport report = await IntegrityCheck.RunAsync(read, Shapes, None);
            Assert.True(report.IsSound, string.Join("\n", report.Problems));
            List<List<string>> rows = await ReadAsync(read, model.TableRoot);
            Assert.Equal(model.Rows.Count + 1, rows.Count);
            Assert.Contains(rows, r => r[2] == "text:Written By Sqlite");
            Assert.Equal(model.Kv.Count + 1, (await ReadAsync(read, model.KvRoot)).Count);
        }
    }

    private static string Sql(string path, string sql)
    {
        ReferenceSqlite.Result result = ReferenceSqlite.Run(path, sql);
        Assert.True(result.ExitCode == 0, result.Error);
        return result.Output;
    }

    // What the engine wrote: t(a INTEGER PRIMARY KEY, b TEXT, c) with indexes t_b on b COLLATE NOCASE DESC and t_bin on
    // b, the WITHOUT ROWID table kv keyed on k COLLATE NOCASE then n DESC, and e(x), filled and emptied.
    private sealed class Model(int pageSize)
    {
        public uint TableRoot { get; private set; }

        public uint IndexRoot { get; private set; }

        public uint BinaryRoot { get; private set; }

        public uint KvRoot { get; private set; }

        public uint EmptyRoot { get; private set; }

        public SortedDictionary<long, (string Name, int Size)> Rows { get; } = [];

        public List<(string K, long N)> Kv { get; } = [];

        public async Task CreateAsync(WriteTransaction tx)
        {
            TableRoot = await tx.CreateTableAsync(None);
            IndexRoot = await tx.CreateIndexAsync(None);
            KvRoot = await tx.CreateIndexAsync(None);
            EmptyRoot = await tx.CreateTableAsync(None);
            BinaryRoot = await tx.CreateIndexAsync(None);
            BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, None);
            await schema.InsertAsync(
                1,
                Schema("table", "t", "t", TableRoot, "CREATE TABLE t(a INTEGER PRIMARY KEY, b TEXT, c)"),
                None
            );
            await schema.InsertAsync(
                2,
                Schema("index", "t_b", "t", IndexRoot, "CREATE INDEX t_b ON t(b COLLATE NOCASE DESC)"),
                None
            );
            await schema.InsertAsync(
                3,
                Schema(
                    "table",
                    "kv",
                    "kv",
                    KvRoot,
                    "CREATE TABLE kv(k TEXT COLLATE NOCASE, n INTEGER, v, PRIMARY KEY (k, n DESC)) WITHOUT ROWID"
                ),
                None
            );
            await schema.InsertAsync(4, Schema("table", "e", "e", EmptyRoot, "CREATE TABLE e(x)"), None);
            await schema.InsertAsync(5, Schema("index", "t_bin", "t", BinaryRoot, "CREATE INDEX t_bin ON t(b)"), None);
            await tx.SetHeaderFieldAsync(HeaderField.SchemaCookie, 1, None);
        }

        public async Task InsertAsync(WriteTransaction tx, long a, bool keep = true)
        {
            string name = Name(a);
            int size = a % 9 == 0 ? pageSize * 2 + 100 : (int)(a % 50);
            BTreeCursor table = await BTreeCursor.OpenAsync(tx, TableRoot, None);
            await table.InsertAsync(a, Record(SqliteValue.Null, Utf8(name), SqliteValue.Blob(new byte[size])), None);
            BTreeCursor index = await BTreeCursor.OpenAsync(tx, IndexRoot, None);
            await index.InsertAsync(IndexKey(name, a), NameShape, SqliteTextEncoding.Utf8, None);
            BTreeCursor binary = await BTreeCursor.OpenAsync(tx, BinaryRoot, None);
            await binary.InsertAsync(IndexKey(name, a), IndexShape.Binary, SqliteTextEncoding.Utf8, None);
            if (keep)
                Rows[a] = (name, size);
        }

        public async Task DeleteAsync(WriteTransaction tx, long a)
        {
            (string name, _) = Rows[a];
            BTreeCursor table = await BTreeCursor.OpenAsync(tx, TableRoot, None);
            Assert.True(await table.SeekAsync(a, None));
            await table.DeleteAsync(None);
            BTreeCursor index = await BTreeCursor.OpenAsync(tx, IndexRoot, None);
            Assert.True(
                await index.SeekAsync(RecordView.Parse(IndexKey(name, a), Limits), NameShape, SqliteTextEncoding.Utf8, None)
            );
            await index.DeleteAsync(None);
            BTreeCursor binary = await BTreeCursor.OpenAsync(tx, BinaryRoot, None);
            RecordView key = RecordView.Parse(IndexKey(name, a), Limits);
            Assert.True(await binary.SeekAsync(key, IndexShape.Binary, SqliteTextEncoding.Utf8, None));
            await binary.DeleteAsync(None);
            Rows.Remove(a);
        }

        public async Task InsertKvAsync(WriteTransaction tx, int k)
        {
            string key = (k % 2 == 0 ? "Key" : "key") + (k % 40).ToString("D2", CultureInfo.InvariantCulture);
            long n = k / 40;
            BTreeCursor kv = await BTreeCursor.OpenAsync(tx, KvRoot, None);
            await kv.InsertAsync(
                Record(Utf8(key), SqliteValue.FromInt64(n), Utf8(new string('v', k % 30))),
                KvShape,
                SqliteTextEncoding.Utf8,
                None
            );
            Kv.Add((key, n));
        }

        public async Task FillAndEmptyAsync(WriteTransaction tx, int rows)
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            for (long x = 1; x <= rows; x++)
                await cursor.InsertAsync(x, Record(SqliteValue.Blob(new byte[x % 9 == 0 ? pageSize + 1 : 40])), None);
            while (await cursor.LastAsync(None))
                await cursor.DeleteAsync(None);
        }

        public string Totals() =>
            string.Create(CultureInfo.InvariantCulture, $"{Rows.Count}|{Rows.Values.Sum(r => r.Size)}.0|{Rows.Keys.Sum()}");

        public string FirstNames(int count) =>
            string.Join(
                "\n",
                Rows.OrderByDescending(r => r.Value.Name.ToLowerInvariant(), StringComparer.Ordinal)
                    .ThenBy(r => r.Key)
                    .Take(count)
                    .Select(r => r.Value.Name)
            );

        public string BinaryOrder() =>
            string.Join(
                ",",
                Rows.OrderBy(r => Convert.ToHexString(Encoding.UTF8.GetBytes(r.Value.Name)), StringComparer.Ordinal)
                    .ThenBy(r => r.Key)
                    .Select(r => r.Key.ToString(CultureInfo.InvariantCulture))
            );

        public string FirstKeys(int count) =>
            string.Join(
                "\n",
                Kv.OrderBy(e => e.K.ToLowerInvariant(), StringComparer.Ordinal)
                    .ThenByDescending(e => e.N)
                    .Take(count)
                    .Select(e => e.K + ":" + e.N.ToString(CultureInfo.InvariantCulture))
            );

        // The names that are not plain all sort after "name" in descending order, so FirstNames reads only plain ones.
        private static string Name(long a)
        {
            string number = (a * 7919 % 1_000).ToString("D3", CultureInfo.InvariantCulture);
            return (a % 11) switch
            {
                1 => "nab\0" + number,
                2 => "NAB\0" + number[..1],
                3 => "mañana " + number,
                4 => "MAÑANA",
                5 => "na",
                _ => (a % 3 == 0 ? "NAME " : "name ") + number,
            };
        }

        private static byte[] IndexKey(string name, long a) => Record(Utf8(name), SqliteValue.FromInt64(a));

        private static byte[] Schema(string type, string name, string table, uint root, string sql) =>
            Record(
                Utf8(type),
                Utf8(name),
                Utf8(table),
                SqliteValue.FromInt64(root),
                SqliteValue.Text(Encoding.UTF8.GetBytes(sql))
            );
    }
}

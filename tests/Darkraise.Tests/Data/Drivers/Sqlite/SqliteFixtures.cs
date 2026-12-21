using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Data.Drivers.Sqlite;

// The fixtures of tools/data/sqlite/fixtures.py and what fixtures.json says Python read from them. Every test opens a
// copy held in a FaultFileSystem, never the committed file.
internal static class SqliteFixtures
{
    private static readonly Lazy<JsonElement> Document = new(() =>
        JsonDocument.Parse(File.ReadAllBytes(VerificationAssets.Path("sqlite/fixtures.json"))).RootElement
    );

    public static IEnumerable<string> Names => Document.Value.GetProperty("fixtures").EnumerateObject().Select(p => p.Name);

    public static TheoryData<string> All => [.. Names];

    public static JsonElement Entry(string name) => Document.Value.GetProperty("fixtures").GetProperty(name);

    public static byte[] Bytes(string name) => File.ReadAllBytes(VerificationAssets.Path("sqlite/" + name));

    public static Dictionary<string, IndexShape> Shapes(string name)
    {
        var shapes = new Dictionary<string, IndexShape>(StringComparer.Ordinal);
        if (!Entry(name).TryGetProperty("indexShapes", out JsonElement element))
            return shapes;
        foreach (JsonProperty index in element.EnumerateObject())
        {
            var columns = index
                .Value.EnumerateArray()
                .Select(c => new IndexColumn(
                    c.GetProperty("collation").GetString() switch
                    {
                        "NOCASE" => SqliteCollation.NoCase,
                        "RTRIM" => SqliteCollation.RTrim,
                        _ => SqliteCollation.Binary,
                    },
                    c.GetProperty("descending").GetBoolean()
                ))
                .ToList();
            shapes[index.Name] = new IndexShape(columns);
        }
        return shapes;
    }

    public static async Task<Opened> OpenAsync(byte[] image, PagerOptions? options = null)
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", image);
        StorageLease lease = await DatabaseStorage.OpenAsync(
            fs,
            "db",
            new StorageOptions { ReadOnly = true },
            CancellationToken.None
        );
        try
        {
            PageStore store = await PageStore.OpenAsync(
                lease.Storage.File,
                options ?? new PagerOptions(),
                4096,
                CancellationToken.None
            );
            return new Opened(lease, store);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    // A fixture with a journal or a write-ahead log opens through the engine, writable, so its hot journal is rolled back
    // and its log recovered as native SQLite does it; the files its journal names are placed beside it under their own
    // names.
    public static async Task<Opened> OpenAsync(string name)
    {
        if (!HasJournal(name) && !HasLog(name))
            return await OpenAsync(Bytes(name));
        FaultFileSystem fs = FileSystem(name);
        SqliteDatabase db = await SqliteDatabase.OpenAsync(fs, "db", new SqliteEngineOptions(), CancellationToken.None);
        return new Opened(db, db.Engine.Store);
    }

    // The fixture as "db", its journal as "db-journal", its write-ahead log as "db-wal" and the files its journal names
    // under their own names.
    public static FaultFileSystem FileSystem(string name)
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", Bytes(name));
        if (HasJournal(name))
            fs.AddFile("db-journal", Bytes(name + "-journal"));
        if (HasLog(name))
            fs.AddFile("db-wal", Bytes(name + "-wal"));
        if (Entry(name).TryGetProperty("companions", out JsonElement companions))
        {
            foreach (JsonElement companion in companions.EnumerateArray())
                fs.AddFile(companion.GetString()!, Bytes(companion.GetString()!));
        }
        return fs;
    }

    public static bool HasJournal(string name) => File.Exists(VerificationAssets.Path("sqlite/" + name + "-journal"));

    public static bool HasLog(string name) => File.Exists(VerificationAssets.Path("sqlite/" + name + "-wal"));

    // Every row of a tree in order, each as its values in fixtures.json's form; a table's rows start with the rowid.
    public static Task<List<List<string>>> ReadTreeAsync(PageStore store, uint root, int? rowidAlias = null) =>
        ReadTreeAsync(store, root, store.Header.TextEncoding, rowidAlias);

    public static async Task<List<List<string>>> ReadTreeAsync(
        IPageSource store,
        uint root,
        SqliteTextEncoding encoding,
        int? rowidAlias = null
    )
    {
        var rows = new List<List<string>>();
        BTreeCursor cursor = await BTreeCursor.OpenAsync(store, root, CancellationToken.None);
        for (
            bool more = await cursor.FirstAsync(CancellationToken.None);
            more;
            more = await cursor.NextAsync(CancellationToken.None)
        )
        {
            RecordView record = await cursor.ReadRecordAsync(CancellationToken.None);
            var row = new List<string>();
            if (cursor.IsTable)
                row.Add(Integer(cursor.Rowid));
            for (int i = 0; i < record.Count; i++)
            {
                if (i == rowidAlias)
                {
                    Assert.Equal(SqliteValueKind.Null, record.Kind(i));
                    row.Add(Integer(cursor.Rowid));
                }
                else
                {
                    row.Add(Value(record, i, encoding));
                }
            }
            rows.Add(row);
        }
        return rows;
    }

    public static List<List<string>> Expected(JsonElement rows) =>
        [.. rows.EnumerateArray().Select(row => row.EnumerateArray().Select(Canonical).ToList())];

    public static string Decode(ReadOnlySpan<byte> text, SqliteTextEncoding encoding) =>
        encoding switch
        {
            SqliteTextEncoding.Utf16Le => Encoding.Unicode.GetString(text),
            SqliteTextEncoding.Utf16Be => Encoding.BigEndianUnicode.GetString(text),
            _ => Encoding.UTF8.GetString(text),
        };

    // One value in a canonical text form shared by both sides of a comparison.
    public static string Value(RecordView record, int index, SqliteTextEncoding encoding) =>
        record.Kind(index) switch
        {
            SqliteValueKind.Null => "null",
            SqliteValueKind.Integer => Integer(record.GetInt64(index)),
            SqliteValueKind.Real => "real:" + Convert.ToHexStringLower(record.Bytes(index)),
            SqliteValueKind.Text => Long("text", Encoding.UTF8.GetBytes(Decode(record.Bytes(index), encoding)), isText: true),
            _ => Long("blob", record.Bytes(index).ToArray(), isText: false),
        };

    private static string Canonical(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
            return "null";
        JsonProperty first = value.EnumerateObject().First();
        return first.Name switch
        {
            "int" => Integer(first.Value.GetInt64()),
            "real" => "real:" + first.Value.GetString(),
            "text" => "text:" + first.Value.GetString(),
            "blob" => "blob:" + first.Value.GetString(),
            "text_sha256" => $"text#{value.GetProperty("length").GetInt64()}:{first.Value.GetString()}",
            _ => $"blob#{value.GetProperty("length").GetInt64()}:{first.Value.GetString()}",
        };
    }

    private static string Integer(long value) => "int:" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private const int Inline = 64;

    private static string Long(string kind, byte[] bytes, bool isText)
    {
        if (bytes.Length > Inline)
            return $"{kind}#{bytes.Length}:{Convert.ToHexStringLower(SHA256.HashData(bytes))}";
        return kind + ":" + (isText ? Encoding.UTF8.GetString(bytes) : Convert.ToHexStringLower(bytes));
    }

    public static uint ReadUInt32(byte[] image, int offset) => BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(offset));

    public static void WriteUInt32(byte[] image, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(offset), value);

    public sealed class Opened(IAsyncDisposable owner, PageStore store) : IAsyncDisposable
    {
        public PageStore Store { get; } = store;

        public ValueTask DisposeAsync() => owner.DisposeAsync();
    }
}

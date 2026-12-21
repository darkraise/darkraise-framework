using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlite-file</c> target: a selector byte, then a database image held in memory. An even selector runs the
/// read-only mode: the header and page count, a walk of <c>sqlite_schema</c> and of every tree it names forwards (each
/// record read and each value taken) and backwards, then the integrity check with each index tree given a BINARY
/// shape. The walk reads records until it has read eight times the image's size, so a malformed file whose cells share
/// one overflow chain costs work in proportion to its size; the integrity check reads each chain once by itself. An odd
/// selector runs the read-write mode: the engine opens the image writable and, in one write transaction, gives each of
/// the first four trees <c>sqlite_schema</c> names (and <c>sqlite_schema</c> itself) a small entry and one with an
/// overflow chain, deletes its first entry, and commits, so the write path meets fuzzed pages.
/// </summary>
public static class SqliteFileTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the reader.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const int Limit = 1_048_576;

    internal const long MaxRequest = Limit;

    internal static readonly string[] SharedSources =
    [
        "src/Darkraise/Data/Drivers/Sqlite",
        "src/Darkraise/Data/Drivers/DatabaseLimits.cs",
        "src/Darkraise/Data/Drivers/DatabaseException.cs",
        "src/Darkraise/Data/Drivers/DatabaseProtocolException.cs",
        "src/Darkraise/Data/Drivers/DatabaseConnectionException.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
        "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
    ];

    public static FuzzTarget Target { get; } =
        new(
            "data-sqlite-file",
            [PostgresMessagesTarget.Prefix],
            ["tests/Darkraise.Imaging.Testing/Fuzzing/SqliteFileTarget.cs", .. SharedSources],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    // Built per run, never in a static initializer: under a campaign, instrumented code may run only once the fuzzer's
    // trace map exists.
    internal static PagerOptions Options() =>
        new()
        {
            PageCachePages = 4096,
            Limits = new DatabaseLimits { MaxRowBytes = Limit, MaxFieldBytes = Limit },
        };

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 1 || input.Length - 1 > MaxInputBytes)
            return;
        // Every operation of the in-memory file completes at once, so the awaits below finish on the oracle's thread.
        if ((input.Span[0] & 1) == 0)
            ReadOnlyAsync(input[1..], context).AsTask().GetAwaiter().GetResult();
        else
            ReadWriteAsync(input[1..], context).AsTask().GetAwaiter().GetResult();
    }

    private static async ValueTask ReadWriteAsync(ReadOnlyMemory<byte> image, FuzzContext context)
    {
        CancellationToken token = context.CancellationToken;
        var fs = new FaultFileSystem();
        fs.AddFile("db", image.Span);
        PagerOptions pager = Options();
        var options = new SqliteEngineOptions { PageCachePages = pager.PageCachePages, Limits = pager.Limits };
        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(fs, "db", options, token);
        context.MarkIdentifyDone();
        await using WriteTransaction write = await db.BeginWriteAsync(token);
        var roots = new List<uint> { 1 };
        BTreeCursor schema = await BTreeCursor.OpenAsync(write, 1, token);
        for (
            bool more = schema.IsTable && await schema.FirstAsync(token);
            more && roots.Count < 5;
            more = await schema.NextAsync(token)
        )
        {
            RecordView row = await schema.ReadRecordAsync(token);
            if (row.Count >= 4 && row.Kind(3) == SqliteValueKind.Integer && row.GetInt64(3) is >= 2 and <= uint.MaxValue)
                roots.Add((uint)row.GetInt64(3));
        }
        byte[] small = RecordWriter.Write([SqliteValue.Text("fuzz"u8.ToArray()), SqliteValue.FromInt64(1)], 4, pager.Limits);
        byte[] large = RecordWriter.Write(
            [SqliteValue.Blob(new byte[3 * write.PageSize]), SqliteValue.FromInt64(2)],
            4,
            pager.Limits
        );
        foreach (uint root in roots.Distinct())
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(write, root, token);
            if (cursor.IsTable)
            {
                long next = await cursor.LastAsync(token) && cursor.Rowid < long.MaxValue - 1 ? cursor.Rowid + 1 : 1;
                await cursor.InsertAsync(next, small, token);
                await cursor.InsertAsync(next + 1, large, token);
            }
            else
            {
                await cursor.InsertAsync(small, IndexShape.Binary, SqliteTextEncoding.Utf8, token);
                await cursor.InsertAsync(large, IndexShape.Binary, SqliteTextEncoding.Utf8, token);
            }
            if (await cursor.FirstAsync(token))
                await cursor.DeleteAsync(token);
        }
        await write.CommitAsync(token);
    }

    private static async ValueTask ReadOnlyAsync(ReadOnlyMemory<byte> image, FuzzContext context)
    {
        CancellationToken token = context.CancellationToken;
        var fs = new FaultFileSystem();
        fs.AddFile("db", image.Span);
        using SqliteFile file = await fs.OpenAsync("db", SqliteOpenMode.ReadOnly, token);
        PageStore store = await PageStore.OpenAsync(file, Options(), 4096, token);
        context.MarkIdentifyDone();
        await WalkAsync(store, 8L * Math.Max(image.Length, 4096), token);
    }

    // Every tree sqlite_schema names, forwards with each value taken and backwards, while the budget of payload bytes
    // lasts; then the integrity check with each index tree given a BINARY shape.
    internal static async ValueTask WalkAsync(IPageSource store, long budget, CancellationToken token)
    {
        var shapes = new Dictionary<string, IndexShape>(StringComparer.Ordinal);
        var roots = new List<uint> { 1 };
        BTreeCursor schema = await BTreeCursor.OpenAsync(store, 1, token);
        for (bool more = schema.IsTable && await schema.FirstAsync(token); more; more = await schema.NextAsync(token))
        {
            budget -= schema.CurrentCell.PayloadSize;
            if (budget < 0)
                break;
            RecordView row = await schema.ReadRecordAsync(token);
            if (row.Count < 4 || row.Kind(3) != SqliteValueKind.Integer || row.GetInt64(3) is < 2 or > uint.MaxValue)
                continue;
            roots.Add((uint)row.GetInt64(3));
            if (row.Kind(1) == SqliteValueKind.Text)
                shapes[System.Text.Encoding.UTF8.GetString(row.Bytes(1))] = IndexShape.Binary;
        }
        foreach (uint root in roots)
        {
            BTreeCursor cursor = await BTreeCursor.OpenAsync(store, root, token);
            for (bool more = await cursor.FirstAsync(token); more && budget >= 0; more = await cursor.NextAsync(token))
            {
                budget -= cursor.CurrentCell.PayloadSize;
                if (budget < 0)
                    break;
                RecordView record = await cursor.ReadRecordAsync(token);
                for (int i = 0; i < record.Count; i++)
                    Touch(record, i);
            }
            for (bool more = await cursor.LastAsync(token); more; more = await cursor.PreviousAsync(token)) { }
        }
        _ = await IntegrityCheck.RunAsync(store, shapes, token);
    }

    private static void Touch(RecordView record, int index)
    {
        switch (record.Kind(index))
        {
            case SqliteValueKind.Integer:
                _ = record.GetInt64(index);
                break;
            case SqliteValueKind.Real:
                _ = record.GetDouble(index);
                break;
            case SqliteValueKind.Text or SqliteValueKind.Blob:
                _ = record.Bytes(index).Length;
                break;
        }
    }
}

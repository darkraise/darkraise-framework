using System.Collections.Concurrent;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Tests.Data.Drivers.Sqlite.BTree;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// The files a workload starts from, all of them durable, and the database they hold.
internal sealed record FaultStart(FaultFileSystem Files, byte[] Image);

// The database the workloads change: t(id INTEGER PRIMARY KEY, name, body) with the index t_name, the table `dropped`,
// both with overflow chains, and a freelist. Its pages hold two sectors, so a write of one can tear.
internal static class FaultDatabase
{
    public const uint Table = 2;
    public const uint Index = 3;
    public const uint Dropped = 4;
    public const long DroppedSchemaRow = 3;
    public const int Rows = 60;

    private static readonly ConcurrentDictionary<FaultMode, Lazy<Task<FaultStart>>> Starts = new();

    public static Dictionary<string, IndexShape> Shapes { get; } = new() { ["t_name"] = IndexShape.Binary };

    public static int BodySize(long id) => id % 10 == 0 ? 2_500 : (int)(id * 13 % 90);

    public static byte[] Row(long id, int size) =>
        Record(SqliteValue.Null, Utf8(Name(id)), SqliteValue.Blob(Enumerable.Repeat((byte)id, size).ToArray()));

    public static byte[] Key(long id) => Record(Utf8(Name(id)), SqliteValue.FromInt64(id));

    public static byte[] TableSchema(string table, uint root) =>
        TreeLifecycleTests.SchemaRow("table", table, table, root, $"CREATE TABLE {table}(id INTEGER PRIMARY KEY, name, body)");

    // In WAL mode the last commits are still in the log.
    public static Task<FaultStart> StartAsync(FaultMode mode) =>
        Starts.GetOrAdd(mode, static key => new(() => BuildAsync(key))).Value;

    // Files as they are at this moment, with the process gone and nothing lost.
    public static FaultFileSystem Copy(FaultFileSystem fs) =>
        fs.Crash(fs.Operations, LossPattern.KeepUnsynced, seed: 0, inFlightFrom: fs.Operations);

    private static string Name(long id) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"name {id * 7919 % 1000:D3} of row {id}");

    private static async Task<FaultStart> BuildAsync(FaultMode mode)
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        await using SqliteDatabase db = await OpenAsync(fs, mode.Options);
        var run = new FaultRun(fs, [], mode.Options, None);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            Assert.Equal(Table, await tx.CreateTableAsync(None));
            Assert.Equal(Index, await tx.CreateIndexAsync(None));
            Assert.Equal(Dropped, await tx.CreateTableAsync(None));
            BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, None);
            await schema.InsertAsync(1, TableSchema("t", Table), None);
            await schema.InsertAsync(
                2,
                TreeLifecycleTests.SchemaRow("index", "t_name", "t", Index, "CREATE INDEX t_name ON t(name)"),
                None
            );
            await schema.InsertAsync(DroppedSchemaRow, TableSchema("dropped", Dropped), None);
            BTreeCursor dropped = await BTreeCursor.OpenAsync(tx, Dropped, None);
            for (long id = 1; id <= 40; id++)
                await dropped.InsertAsync(id, Row(id, id % 8 == 0 ? 2_200 : 50), None);
            for (long id = 1; id <= Rows + 4; id++)
                await run.InsertAsync(tx, id, id > Rows ? 1_500 : BodySize(id));
            await tx.SetHeaderFieldAsync(HeaderField.SchemaCookie, 100, None);
            await tx.CommitAsync(None);
        }
        if (mode.IsWal)
            await db.SwitchToWalAsync(None);
        // Commits of one frame each at the front of the log: the frames a restarted log leaves of them are sound commits
        // of older pages, which a recovery must not play back.
        for (uint version = 1; version <= 6; version++)
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await tx.SetHeaderFieldAsync(HeaderField.UserVersion, version, None);
            await tx.CommitAsync(None);
        }
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (long id = Rows + 1; id <= Rows + 4; id++)
                await run.DeleteAsync(tx, id);
            await tx.CommitAsync(None);
        }
        return new FaultStart(Copy(fs), await ImageAsync(db));
    }
}

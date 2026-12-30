using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Data.Testing.Sqlite;

/// <summary>
/// Server-less checks of the SQLite storage engine, on real files except where a check needs a crash. They prove that
/// the engine works in a NativeAOT build that holds no other driver; its own suite is in <c>Darkraise.Tests</c>.
/// </summary>
public static class SqliteEngineChecks
{
    private const string Database = "check.db";
    private const int Rows = 300;

    private static readonly IndexShape NameShape = new([new IndexColumn(SqliteCollation.NoCase, true)]);
    private static readonly Dictionary<string, IndexShape> Shapes = new() { ["t_name"] = NameShape };

    /// <summary>Every kind of value, an overflow chain and an ordered index, in each rollback journal mode and in WAL mode.</summary>
    public static async Task Sqlite_engine_round_trips_in_every_journal_mode(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        foreach (JournalMode? mode in new JournalMode?[] { JournalMode.Truncate, JournalMode.Persist, JournalMode.Delete, null })
        {
            using Folder folder = new();
            SqliteEngineOptions options = new() { JournalMode = mode ?? JournalMode.Truncate, NewPageSize = 1024 };
            Trees trees;
            await using (SqliteDatabase database = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false))
            {
                if (mode is null)
                    await database.SwitchToWalAsync(cancellation).ConfigureAwait(false);
                trees = await FillAsync(database, Rows, cancellation).ConfigureAwait(false);
            }

            string what = mode?.ToString() ?? "Wal";
            await using SqliteDatabase reopened = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false);
            Check.Equal(mode is null, reopened.Engine.IsWal, $"{what}: the file kept its journal mode");
            using ReadTransaction read = await reopened.BeginReadAsync(cancellation).ConfigureAwait(false);
            await SoundAsync(read, what, cancellation).ConfigureAwait(false);
            await HoldsAsync(read, trees, Rows, what, cancellation).ConfigureAwait(false);
        }
    }

    public static async Task Sqlite_engine_undoes_a_savepoint_and_a_transaction(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        using Folder folder = new();
        SqliteEngineOptions options = new();
        await using SqliteDatabase database = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false);
        Trees trees = await FillAsync(database, 20, cancellation).ConfigureAwait(false);

        await using (WriteTransaction transaction = await database.BeginWriteAsync(cancellation).ConfigureAwait(false))
        {
            await InsertAsync(transaction, trees, 21, 25, cancellation).ConfigureAwait(false);
            transaction.Savepoint("s");
            await InsertAsync(transaction, trees, 26, 200, cancellation).ConfigureAwait(false);
            await transaction.RollbackToAsync("s", cancellation).ConfigureAwait(false);
            transaction.Release("s");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await using (WriteTransaction transaction = await database.BeginWriteAsync(cancellation).ConfigureAwait(false))
        {
            await InsertAsync(transaction, trees, 26, 200, cancellation).ConfigureAwait(false);
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }

        using ReadTransaction read = await database.BeginReadAsync(cancellation).ConfigureAwait(false);
        await SoundAsync(read, "after the rollbacks", cancellation).ConfigureAwait(false);
        await HoldsAsync(read, trees, 25, "after the rollbacks", cancellation).ConfigureAwait(false);
    }

    /// <summary>A crash before each operation of a commit leaves the rows before it or after it, once recovered.</summary>
    public static async Task Sqlite_engine_recovers_a_crashed_commit(DatabaseServer server, CancellationToken cancellation)
    {
        foreach (bool wal in new[] { false, true })
        {
            FaultFileSystem files = new();
            SqliteEngineOptions options = new() { NewPageSize = 512 };
            Trees trees;
            int start;
            int committed;
            await using (SqliteDatabase database = await OpenAsync(files, options, cancellation).ConfigureAwait(false))
            {
                if (wal)
                    await database.SwitchToWalAsync(cancellation).ConfigureAwait(false);
                trees = await FillAsync(database, 10, cancellation).ConfigureAwait(false);
                start = files.Operations;
                await using WriteTransaction transaction = await database.BeginWriteAsync(cancellation).ConfigureAwait(false);
                await InsertAsync(transaction, trees, 11, 20, cancellation).ConfigureAwait(false);
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
                committed = files.Operations;
            }

            int kept = 0;
            for (int operation = start; operation <= committed; operation++)
            {
                string what = $"{(wal ? "Wal" : "Truncate")}: a crash before operation {operation}";
                FaultFileSystem crashed = files.Crash(operation, LossPattern.Seeded, seed: operation, inFlightFrom: start);
                await using SqliteDatabase recovered = await OpenAsync(crashed, options, cancellation).ConfigureAwait(false);
                using ReadTransaction read = await recovered.BeginReadAsync(cancellation).ConfigureAwait(false);
                await SoundAsync(read, what, cancellation).ConfigureAwait(false);
                int rows = await CountAsync(read, trees.Table, cancellation).ConfigureAwait(false);
                Check.True(rows == 20 || (rows == 10 && operation < committed), $"{what} leaves {rows} rows");
                await HoldsAsync(read, trees, rows, what, cancellation).ConfigureAwait(false);
                kept += rows == 10 ? 1 : 0;
            }
            Check.True(kept > 0, "some crash undid the commit");
        }
    }

    public static async Task Sqlite_engine_reads_a_snapshot_beside_a_writer(DatabaseServer server, CancellationToken cancellation)
    {
        using Folder folder = new();
        SqliteEngineOptions options = new();
        await using SqliteDatabase database = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false);
        await database.SwitchToWalAsync(cancellation).ConfigureAwait(false);
        Trees trees = await FillAsync(database, 10, cancellation).ConfigureAwait(false);

        using (ReadTransaction before = await database.BeginReadAsync(cancellation).ConfigureAwait(false))
        {
            await using (WriteTransaction transaction = await database.BeginWriteAsync(cancellation).ConfigureAwait(false))
            {
                await InsertAsync(transaction, trees, 11, 60, cancellation).ConfigureAwait(false);
                await transaction.CommitAsync(cancellation).ConfigureAwait(false);
            }
            await HoldsAsync(before, trees, 10, "the older snapshot", cancellation).ConfigureAwait(false);
            using ReadTransaction after = await database.BeginReadAsync(cancellation).ConfigureAwait(false);
            await HoldsAsync(after, trees, 60, "a snapshot after the commit", cancellation).ConfigureAwait(false);
        }

        CheckpointResult checkpoint = await database.CheckpointAsync(cancellation).ConfigureAwait(false);
        Check.True(checkpoint.LogFrames > 0, "the log holds the commits");
        Check.Equal(checkpoint.LogFrames, checkpoint.CopiedFrames, "frames copied once no reader needs them");
        using ReadTransaction last = await database.BeginReadAsync(cancellation).ConfigureAwait(false);
        await SoundAsync(last, "after the checkpoint", cancellation).ConfigureAwait(false);
        await HoldsAsync(last, trees, 60, "after the checkpoint", cancellation).ConfigureAwait(false);
    }

    public static async Task Sqlite_engine_shares_one_file_between_its_handles(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        using Folder folder = new();
        SqliteEngineOptions options = new() { BusyTimeout = TimeSpan.FromMilliseconds(50) };
        SqliteEngineOptions readOnly = options with { ReadOnly = true };
        Trees trees;
        await using (SqliteDatabase writable = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false))
        {
            trees = await FillAsync(writable, 10, cancellation).ConfigureAwait(false);
            await using SqliteDatabase second = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false);
            Check.True(ReferenceEquals(writable.Engine, second.Engine), "two handles of a file share its engine");
        }

        await using (SqliteDatabase reader = await OpenAsync(folder.Database, readOnly, cancellation).ConfigureAwait(false))
        {
            using ReadTransaction read = await reader.BeginReadAsync(cancellation).ConfigureAwait(false);
            await HoldsAsync(read, trees, 10, "a read-only handle", cancellation).ConfigureAwait(false);
            DatabaseConnectionException refused = await Check
                .ThrowsAsync<DatabaseConnectionException>(
                    async () => await reader.BeginWriteAsync(cancellation).ConfigureAwait(false),
                    "a write on a read-only handle"
                )
                .ConfigureAwait(false);
            Check.True(!refused.IsTransient, "a write on a read-only handle never succeeds later");
        }

        FaultFileSystem files = new();
        files.AddFile(Database, await File.ReadAllBytesAsync(folder.Database, cancellation).ConfigureAwait(false));
        using IDisposable held = files.HoldExternalLock(Database, StorageOptions.DefaultLockOffset, 512, shared: true);
        DatabaseConnectionException busy = await Check
            .ThrowsAsync<DatabaseConnectionException>(
                async () => await OpenAsync(files, options, cancellation).ConfigureAwait(false),
                "an open while another process holds a lock"
            )
            .ConfigureAwait(false);
        Check.True(busy.IsTransient, "a file another process uses is busy, which is transient");
    }

    public static async Task Sqlite_engine_refuses_a_malformed_file(DatabaseServer server, CancellationToken cancellation)
    {
        using Folder folder = new();
        SqliteEngineOptions options = new();
        Trees trees;
        await using (SqliteDatabase database = await OpenAsync(folder.Database, options, cancellation).ConfigureAwait(false))
            trees = await FillAsync(database, 10, cancellation).ConfigureAwait(false);
        byte[] image = await File.ReadAllBytesAsync(folder.Database, cancellation).ConfigureAwait(false);

        byte[] text = Encoding.ASCII.GetBytes(new string('x', image.Length));
        await RefusedAsync("a file that is no database", text, _ => Task.CompletedTask).ConfigureAwait(false);

        byte[] tree = [.. image];
        tree.AsSpan((int)(trees.Table - 1) * options.NewPageSize, 100).Fill(0xFF);
        await RefusedAsync(
                "a tree page of garbage",
                tree,
                async database =>
                {
                    using ReadTransaction read = await database.BeginReadAsync(cancellation).ConfigureAwait(false);
                    await CountAsync(read, trees.Table, cancellation).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);

        async Task RefusedAsync(string what, byte[] content, Func<SqliteDatabase, Task> use)
        {
            FaultFileSystem files = new();
            files.AddFile(Database, content);
            await Check
                .ThrowsAsync<DatabaseProtocolException>(
                    async () =>
                    {
                        await using SqliteDatabase database = await OpenAsync(files, options, cancellation).ConfigureAwait(false);
                        await use(database).ConfigureAwait(false);
                    },
                    what
                )
                .ConfigureAwait(false);
        }
    }

    // t(id INTEGER PRIMARY KEY, name TEXT, i, r, n, body BLOB) with the index t_name on name COLLATE NOCASE DESC.
    private static async Task<Trees> FillAsync(SqliteDatabase database, int rows, CancellationToken cancellation)
    {
        await using WriteTransaction transaction = await database.BeginWriteAsync(cancellation).ConfigureAwait(false);
        Trees trees = new(
            await transaction.CreateTableAsync(cancellation).ConfigureAwait(false),
            await transaction.CreateIndexAsync(cancellation).ConfigureAwait(false)
        );
        BTreeCursor schema = await BTreeCursor.OpenAsync(transaction, 1, cancellation).ConfigureAwait(false);
        await schema
            .InsertAsync(
                1,
                Schema("table", "t", trees.Table, "CREATE TABLE t(id INTEGER PRIMARY KEY, name TEXT, i, r, n, body BLOB)"),
                cancellation
            )
            .ConfigureAwait(false);
        await schema
            .InsertAsync(
                2,
                Schema("index", "t_name", trees.Index, "CREATE INDEX t_name ON t(name COLLATE NOCASE DESC)"),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(transaction, trees, 1, rows, cancellation).ConfigureAwait(false);
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        return trees;
    }

    private static async Task InsertAsync(
        WriteTransaction transaction,
        Trees trees,
        int first,
        int last,
        CancellationToken cancellation
    )
    {
        BTreeCursor table = await BTreeCursor.OpenAsync(transaction, trees.Table, cancellation).ConfigureAwait(false);
        BTreeCursor index = await BTreeCursor.OpenAsync(transaction, trees.Index, cancellation).ConfigureAwait(false);
        for (int id = first; id <= last; id++)
        {
            byte[] record = Record(
                SqliteValue.Null,
                Text(Name(id)),
                SqliteValue.FromInt64(Integer(id)),
                SqliteValue.FromDouble(id + 0.5),
                SqliteValue.Null,
                SqliteValue.Blob(Body(id))
            );
            await table.InsertAsync(id, record, cancellation).ConfigureAwait(false);
            await index
                .InsertAsync(Record(Text(Name(id)), SqliteValue.FromInt64(id)), NameShape, SqliteTextEncoding.Utf8, cancellation)
                .ConfigureAwait(false);
        }
    }

    // The table holds exactly the rows 1 to count, and the index names them in its own order.
    private static async Task HoldsAsync(IPageSource source, Trees trees, int count, string what, CancellationToken cancellation)
    {
        BTreeCursor table = await BTreeCursor.OpenAsync(source, trees.Table, cancellation).ConfigureAwait(false);
        int id = 0;
        for (
            bool more = await table.FirstAsync(cancellation).ConfigureAwait(false);
            more;
            more = await table.NextAsync(cancellation).ConfigureAwait(false)
        )
        {
            id++;
            Check.Equal(id, table.Rowid, $"{what}: rowid");
            RecordView row = await table.ReadRecordAsync(cancellation).ConfigureAwait(false);
            Check.Equal(6, row.Count, $"{what}: columns of row {id}");
            Check.True(row.Kind(0) == SqliteValueKind.Null && row.Kind(4) == SqliteValueKind.Null, $"{what}: nulls of row {id}");
            Check.Equal(Name(id), Encoding.UTF8.GetString(row.Bytes(1)), $"{what}: text of row {id}");
            Check.Equal(Integer(id), row.GetInt64(2), $"{what}: integer of row {id}");
            Check.Equal(id + 0.5, row.GetDouble(3), $"{what}: real of row {id}");
            Check.True(row.Bytes(5).SequenceEqual(Body(id)), $"{what}: blob of row {id}");
        }
        Check.Equal(count, id, $"{what}: rows");

        string[] expected =
        [
            .. Enumerable
                .Range(1, count)
                .OrderByDescending(Name, StringComparer.OrdinalIgnoreCase)
                .Select(row => row.ToString(CultureInfo.InvariantCulture)),
        ];
        List<string> listed = [];
        BTreeCursor index = await BTreeCursor.OpenAsync(source, trees.Index, cancellation).ConfigureAwait(false);
        for (
            bool more = await index.FirstAsync(cancellation).ConfigureAwait(false);
            more;
            more = await index.NextAsync(cancellation).ConfigureAwait(false)
        )
        {
            RecordView entry = await index.ReadRecordAsync(cancellation).ConfigureAwait(false);
            listed.Add(entry.GetInt64(1).ToString(CultureInfo.InvariantCulture));
        }
        Check.Equal(string.Join(',', expected), string.Join(',', listed), $"{what}: the index's order");
    }

    private static async Task<int> CountAsync(IPageSource source, uint root, CancellationToken cancellation)
    {
        BTreeCursor cursor = await BTreeCursor.OpenAsync(source, root, cancellation).ConfigureAwait(false);
        int count = 0;
        for (
            bool more = await cursor.FirstAsync(cancellation).ConfigureAwait(false);
            more;
            more = await cursor.NextAsync(cancellation).ConfigureAwait(false)
        )
            count++;
        return count;
    }

    private static async Task SoundAsync(IPageSource source, string what, CancellationToken cancellation)
    {
        IntegrityReport report = await IntegrityCheck.RunAsync(source, Shapes, cancellation).ConfigureAwait(false);
        Check.True(report.IsSound, $"{what}: {string.Join("; ", report.Problems)}");
        Check.Equal(0, report.UncheckedIndexes.Count, $"{what}: unchecked indexes");
    }

    private static ValueTask<SqliteDatabase> OpenAsync(
        string path,
        SqliteEngineOptions options,
        CancellationToken cancellation
    ) => SqliteDatabase.OpenAsync(path, options, cancellation);

    private static ValueTask<SqliteDatabase> OpenAsync(
        FaultFileSystem files,
        SqliteEngineOptions options,
        CancellationToken cancellation
    ) => SqliteDatabase.OpenAsync(files, Database, options, cancellation);

    // Unique without regard to case, and not in the order of the ids.
    private static string Name(int id) =>
        (id % 2 == 0 ? "Näme " : "näme ") + (id * 7919 % 10_007).ToString("D5", CultureInfo.InvariantCulture);

    private static long Integer(int id) => id % 3 == 0 ? long.MinValue + id : id * 1_000_003L;

    private static byte[] Body(int id)
    {
        byte[] body = new byte[id % 10 == 0 ? 5_000 : id % 40];
        body.AsSpan().Fill((byte)id);
        return body;
    }

    private static SqliteValue Text(string value) => SqliteValue.Text(Encoding.UTF8.GetBytes(value));

    private static byte[] Schema(string type, string name, uint root, string sql) =>
        Record(Text(type), Text(name), Text("t"), SqliteValue.FromInt64(root), Text(sql));

    private static byte[] Record(params SqliteValue[] values) => RecordWriter.Write(values, 4, new DatabaseLimits());

    private readonly record struct Trees(uint Table, uint Index);

    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("darkraise-sqlite-checks-");

        public string Database => Path.Combine(_directory.FullName, SqliteEngineChecks.Database);

        public void Dispose() => _directory.Delete(recursive: true);
    }
}

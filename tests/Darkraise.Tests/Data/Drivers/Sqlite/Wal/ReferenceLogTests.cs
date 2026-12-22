using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// A2 and A4 in WAL mode against the reference sqlite3: it recovers logs the engine left, and the engine meets logs that
// sqlite3 writes beside it.
[Trait("Category", ReferenceSqlite.Category)]
public sealed class ReferenceLogTests : IDisposable
{
    // page-4096.db's table "empty": a root leaf with no cell.
    private const uint EmptyRoot = 4;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-log-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public ReferenceLogTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "test.db");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Sqlite3_reads_a_log_the_engine_left_after_every_kind_of_transaction()
    {
        Assert.NotEmpty(ReferenceSqlite.Executable);
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await Logs.OpenWalAsync(fs, Options(cachePages: 4));
        long rows = 0;
        async Task InsertAsync(int count, bool commit = true, bool undoHalf = false)
        {
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, EmptyRoot, None);
            for (int i = 1; i <= count; i++)
            {
                if (undoHalf && i == count / 2 + 1)
                    tx.Savepoint("half");
                await cursor.InsertAsync(rows + i, Record(Utf8(new string('r', i % 40 == 0 ? 9_000 : 200))), None);
            }
            if (undoHalf)
                await tx.RollbackToAsync("half", None);
            if (!commit)
                return;
            await tx.CommitAsync(None);
            rows += undoHalf ? count / 2 : count;
        }

        async Task CompareAsync()
        {
            await File.WriteAllBytesAsync(_path, fs.ReadFile("db")!);
            await File.WriteAllBytesAsync(_path + "-wal", fs.ReadFile("db-wal")!);
            Assert.Equal("ok", Sql("PRAGMA integrity_check;"));
            Assert.Equal(
                string.Create(CultureInfo.InvariantCulture, $"{rows}|{rows * (rows + 1) / 2}"),
                Sql("SELECT count(*), sum(rowid) FROM empty;")
            );
            Assert.False(File.Exists(_path + "-wal"));
        }

        await InsertAsync(3);
        await CompareAsync();
        await InsertAsync(150);
        await CompareAsync();
        await InsertAsync(100, commit: false);
        await CompareAsync();
        await InsertAsync(120, undoHalf: true);
        await CompareAsync();
        await db.CheckpointAsync(None);
        await CompareAsync();
        await InsertAsync(2);
        Assert.True(db.Engine.Log!.Frames < 10);
        await CompareAsync();
        await InsertAsync(60, commit: false);
        await CompareAsync();
        using ReadTransaction read = await db.BeginReadAsync(None);
        Assert.Equal(rows, (await ReadAsync(read, EmptyRoot)).Count);
    }

    // Native WAL connections lock the -shm file, so on Linux a read-only engine keeps them neither from writing nor from
    // checkpointing (D3); on Windows its lock does.
    [Fact]
    public async Task A_read_only_engine_follows_what_sqlite3_commits_checkpoints_and_restarts()
    {
        Assert.NotEmpty(ReferenceSqlite.Executable);
        Assert.SkipUnless(OsFileSystem.Instance.LockScope == LockScope.Process, "native writers are kept out elsewhere");
        Sql("PRAGMA page_size=4096; CREATE TABLE t(x INTEGER PRIMARY KEY, y); PRAGMA journal_mode=WAL;");
        const uint root = 2;
        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(_path, Options() with { ReadOnly = true }, None);
        for (int round = 1; round <= 12; round++)
        {
            ReadTransaction before = await db.BeginReadAsync(None);
            Sql(
                $"INSERT INTO t(y) VALUES (zeroblob(3000)), ('{round}'); {(round % 3 == 0 ? "PRAGMA wal_checkpoint(RESTART);" : "")}"
            );
            Assert.True(File.Exists(_path + "-wal"));

            using ReadTransaction after = await db.BeginReadAsync(None);

            Assert.Equal(2 * round, (await ReadAsync(after, root)).Count);
            await IntegrityCheck.RunAsync(
                after,
                new Dictionary<string, Darkraise.Data.Drivers.Sqlite.Records.IndexShape>(),
                None
            );
            before.Dispose();
        }
    }

    [Fact]
    public async Task On_posix_a_process_that_got_in_through_dropped_locks_is_found_by_the_log()
    {
        Assert.NotEmpty(ReferenceSqlite.Executable);
        Assert.SkipUnless(OsFileSystem.Instance.LockScope == LockScope.Process, "POSIX record locks only");
        Sql("CREATE TABLE t(x);");
        await using SqliteDatabase db = await SqliteDatabase.OpenAsync(_path, Options(), None);
        await db.SwitchToWalAsync(None);
        Assert.True(ReferenceSqlite.Run(_path, "SELECT count(*) FROM t;").IsLocked);
        using (ReadTransaction read = await db.BeginReadAsync(None)) { }

        File.Copy(_path, _path + ".copy");
        Sql("INSERT INTO t VALUES (1);");

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
        Assert.False(lost.IsTransient);
        await db.DisposeAsync();
        Assert.Equal("1", Sql("SELECT count(*) FROM t;"));
    }

    private string Sql(string sql)
    {
        ReferenceSqlite.Result result = ReferenceSqlite.Run(_path, sql);
        Assert.True(result.ExitCode == 0, result.Error);
        return result.Output;
    }
}

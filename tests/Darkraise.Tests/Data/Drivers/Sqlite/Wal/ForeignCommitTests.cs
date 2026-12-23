using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Wal;

// D2 in WAL mode: a commit another process appended while the locks were dropped is found even where it changed
// neither the log's length nor its header, and the engine's own frames never pass for one.
public sealed class ForeignCommitTests
{
    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("commit")]
    [InlineData("checkpoint")]
    [InlineData("close")]
    public async Task A_commit_appended_into_the_room_of_an_older_run_marks_the_engine_lost(string when)
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        SqliteDatabase db = await RestartedAsync(fs);
        long length = fs.ReadFile("db-wal")!.Length;
        WriteTransaction? tx = when == "commit" ? await db.BeginWriteAsync(None) : null;
        if (tx is not null)
            await MarkAsync(tx, 4, 0x99);
        byte[] theirs = await CommitElsewhereAsync(fs, (3, 0x32));
        Assert.Equal(length, theirs.Length);
        int start = fs.Operations;

        Exception? failure = await Record.ExceptionAsync(async () =>
        {
            if (when == "read")
                await db.BeginReadAsync(None);
            else if (when == "write")
                await db.BeginWriteAsync(None);
            else if (when == "commit")
                await tx!.CommitAsync(None);
            else if (when == "checkpoint")
                await db.CheckpointAsync(None);
        });

        if (when != "close")
            Assert.False(Assert.IsType<DatabaseConnectionException>(failure).IsTransient);
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(fs, start));
        Assert.Equal(theirs, fs.ReadFile("db-wal"));
        Assert.Equal(0x32, Mark(await ReopenedImageAsync(fs), PageSize, 3));
    }

    // A rollback after a spill cuts the transaction's frames, sound and with the run's salts, from the log, and the
    // older run's room behind them with it.
    [Fact]
    public async Task The_engine_s_own_abandoned_frames_do_not_count()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        await using SqliteDatabase db = await RestartedAsync(fs, cachePages: 2);
        for (int round = 0; round < 3; round++)
        {
            await using (WriteTransaction tx = await db.BeginWriteAsync(None))
            {
                for (uint page = 2; page <= 7; page++)
                    await MarkAsync(tx, page, 0xEE);
                await tx.RollbackAsync(None);
            }
            Assert.Equal(WalFrame.Offset(db.Engine.Log!.Frames + 1, PageSize), fs.ReadFile("db-wal")!.Length);
            using (ReadTransaction read = await db.BeginReadAsync(None))
                Assert.NotEqual(0xEE, await MarkOfAsync(read, 3));
            await CommitAsync(db, (3, (byte)round));
            using ReadTransaction after = await db.BeginReadAsync(None);
            Assert.Equal(round, await MarkOfAsync(after, 3));
        }
    }

    // The other process runs the transaction this engine spilled, so its first frames are the same bytes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_commit_that_starts_with_the_engine_s_own_frames_is_found_and_kept(bool beforeRollback)
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        SqliteDatabase db = await RestartedAsync(fs, cachePages: 2);
        (uint, byte)[] marks = [(2, 0xEE), (3, 0xEE), (4, 0xEE), (5, 0xEE)];
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        foreach ((uint page, byte mark) in marks)
            await MarkAsync(tx, page, mark);
        if (!beforeRollback)
            await tx.RollbackAsync(None);
        await CommitElsewhereAsync(fs, Options(cachePages: 2), marks);
        byte[] theirs = fs.ReadFile("db-wal")!;
        int start = fs.Operations;
        await tx.RollbackAsync(None);

        var lost = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));

        Assert.False(lost.IsTransient);
        await db.DisposeAsync();
        Assert.Empty(TraceFrom(fs, start));
        Assert.Equal(theirs, fs.ReadFile("db-wal"));
        Assert.Equal(0xEE, Mark(await ReopenedImageAsync(fs), PageSize, 3));
    }

    // Nothing depends on the cut: a rollback whose cut fails is still one, and the frames left count for nothing.
    [Fact]
    public async Task A_rollback_that_cannot_cut_the_log_still_ends_the_transaction_and_says_so()
    {
        FaultFileSystem fs = Fixture(scope: LockScope.Process);
        var warnings = new List<string>();
        await using SqliteDatabase db = await RestartedAsync(fs, cachePages: 2, warnings.Add);
        byte[] before = await ImageAsync(db);
        int length = fs.ReadFile("db-wal")!.Length;
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            for (uint page = 2; page <= 5; page++)
                await MarkAsync(tx, page, 0xEE);
            fs.Fail(fs.Operations, FaultKind.IoError, repeat: 100);
            await tx.RollbackAsync(None);
            fs.ClearFaults();
        }

        Assert.Contains("write-ahead log", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Equal(length, fs.ReadFile("db-wal")!.Length);
        Assert.Equal(before, await ImageAsync(db));
        await CommitAsync(db, (3, 0x33));
        Assert.Equal(0x33, Mark(await ImageAsync(db), PageSize, 3));
    }

    // An engine whose log holds a new run of one commit in front of an older, longer one.
    private static async Task<SqliteDatabase> RestartedAsync(
        FaultFileSystem fs,
        int cachePages = 2_000,
        Action<string>? warning = null
    )
    {
        SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: cachePages) with { Warning = warning });
        for (byte mark = 1; mark <= 6; mark++)
            await CommitAsync(db, (2, mark), (3, mark));
        await db.CheckpointAsync(None);
        await CommitAsync(db, (2, 0x22));
        return db;
    }

    // Another process's commit: an engine over copies of the files makes it, and the log's bytes are written back.
    private static Task<byte[]> CommitElsewhereAsync(FaultFileSystem fs, params (uint Page, byte Mark)[] marks) =>
        CommitElsewhereAsync(fs, Options(), marks);

    private static async Task<byte[]> CommitElsewhereAsync(
        FaultFileSystem fs,
        SqliteEngineOptions options,
        (uint Page, byte Mark)[] marks
    )
    {
        var own = new FaultFileSystem();
        own.AddFile("db", fs.ReadFile("db")!);
        own.AddFile("db-wal", fs.ReadFile("db-wal")!);
        await using SqliteDatabase other = await OpenAsync(own, options);
        await CommitAsync(other, marks);
        byte[] log = own.ReadFile("db-wal")!;
        using SqliteFile file = await fs.OpenAsync("db-wal", SqliteOpenMode.ReadWrite, None);
        await file.WriteAsync(0, log, None);
        return log;
    }
}

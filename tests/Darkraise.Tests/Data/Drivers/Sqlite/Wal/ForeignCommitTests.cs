using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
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

    // Frames of a transaction rolled back after a spill stay in the file behind the last commit, sound and with the
    // run's salts, under a shorter transaction's frames too.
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
            using (ReadTransaction read = await db.BeginReadAsync(None))
                Assert.NotEqual(0xEE, await MarkOfAsync(read, 3));
            await CommitAsync(db, (3, (byte)round));
            using ReadTransaction after = await db.BeginReadAsync(None);
            Assert.Equal(round, await MarkOfAsync(after, 3));
        }
    }

    // An engine whose log holds a new run of one commit in front of an older, longer one.
    private static async Task<SqliteDatabase> RestartedAsync(FaultFileSystem fs, int cachePages = 2_000)
    {
        SqliteDatabase db = await OpenWalAsync(fs, Options(cachePages: cachePages));
        for (byte mark = 1; mark <= 6; mark++)
            await CommitAsync(db, (2, mark), (3, mark));
        await db.CheckpointAsync(None);
        await CommitAsync(db, (2, 0x22));
        return db;
    }

    // Another process's commit: an engine over copies of the files makes it, and the log's bytes are written back.
    private static async Task<byte[]> CommitElsewhereAsync(FaultFileSystem fs, params (uint Page, byte Mark)[] marks)
    {
        var own = new FaultFileSystem();
        own.AddFile("db", fs.ReadFile("db")!);
        own.AddFile("db-wal", fs.ReadFile("db-wal")!);
        await using SqliteDatabase other = await OpenAsync(own);
        await CommitAsync(other, marks);
        byte[] log = own.ReadFile("db-wal")!;
        using SqliteFile file = await fs.OpenAsync("db-wal", SqliteOpenMode.ReadWrite, None);
        await file.WriteAsync(0, log, None);
        return log;
    }
}

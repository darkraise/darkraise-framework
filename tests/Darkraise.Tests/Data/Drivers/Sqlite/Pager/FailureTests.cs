using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D13: failures and cancellation inside a write transaction, in a change, a spill, a commit and a rollback.
public sealed class FailureTests
{
    private const int PageSize = 4096;

    [Fact]
    public async Task A_failed_change_leaves_the_transaction_rollback_only()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);
        await using (WriteTransaction tx = await db.BeginWriteAsync(None))
        {
            fs.Fail(fs.Operations, FaultKind.IoError);
            var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await tx.GetWritablePageAsync(2, None)
            );
            Assert.IsType<IOException>(failed.InnerException);
            Assert.True(tx.IsRollbackOnly);

            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.GetWritablePageAsync(3, None));
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));
            await tx.RollbackAsync(None);
        }
        Assert.Equal(before, fs.ReadFile("db"));
        await using (WriteTransaction next = await db.BeginWriteAsync(None))
        {
            await MarkAsync(next, 2, 0x22);
            await next.CommitAsync(None);
        }
        Assert.Equal(0x22, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    [Fact]
    public async Task A_cancelled_change_leaves_the_transaction_rollback_only()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        using var cancel = new CancellationTokenSource();
        fs.CancelAt(fs.Operations, cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await tx.GetWritablePageAsync(3, cancel.Token));

        Assert.True(tx.IsRollbackOnly);
    }

    private sealed record CommitRun(int Start, int End, int CommitPoint, int? Delete);

    private static async Task<(SqliteDatabase Db, WriteTransaction Tx)> PrepareAsync(
        FaultFileSystem fs,
        SqliteEngineOptions options
    )
    {
        SqliteDatabase db = await OpenAsync(fs, options);
        await using (WriteTransaction first = await db.BeginWriteAsync(None))
        {
            await MarkAsync(first, 6, 0x66);
            await first.CommitAsync(None);
        }
        WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0x22);
        await MarkAsync(tx, 3, 0x33);
        return (db, tx);
    }

    // The same transaction once without faults, for the operation numbers of its commit.
    private static async Task<CommitRun> DryRunAsync(SqliteEngineOptions options)
    {
        FaultFileSystem fs = Fixture();
        (SqliteDatabase db, WriteTransaction tx) = await PrepareAsync(fs, options);
        await using (db)
        {
            int start = fs.Operations;
            await tx.CommitAsync(None);
            await tx.DisposeAsync();
            var trace = fs.Trace.Where(op => op.Index >= start).ToList();
            int dbSync = trace.First(op => op.Kind == FileOperationKind.Sync && op.Path == "db").Index;
            int commitPoint = trace.First(op => op.Index > dbSync && op.Path == "db-journal").Index;
            int? delete = trace.FirstOrDefault(op => op.Kind == FileOperationKind.Delete)?.Index;
            return new CommitRun(start, fs.Operations, commitPoint, delete);
        }
    }

    [Theory]
    [InlineData((int)JournalMode.Truncate)]
    [InlineData((int)JournalMode.Persist)]
    [InlineData((int)JournalMode.Delete)]
    public async Task An_io_error_at_each_operation_of_a_commit_rolls_back_before_the_commit_point_and_is_unknown_from_it(
        int modeValue
    )
    {
        var warnings = new List<string>();
        SqliteEngineOptions options = Options((JournalMode)modeValue) with { Warning = warnings.Add };
        CommitRun run = await DryRunAsync(options);

        for (int at = run.Start; at < run.End; at++)
        {
            warnings.Clear();
            FaultFileSystem fs = Fixture();
            (SqliteDatabase db, WriteTransaction tx) = await PrepareAsync(fs, options);
            byte[] before = fs.ReadFile("db")!;
            Assert.Equal(run.Start, fs.Operations);
            fs.Fail(at, FaultKind.IoError);
            await using (db)
            {
                if (at == run.Delete)
                {
                    await tx.CommitAsync(None);
                    Assert.Single(warnings);
                    continue;
                }
                var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));
                await tx.DisposeAsync();
                Assert.False(failed.IsTransient);
                if (at < run.CommitPoint)
                {
                    Assert.False(failed.OutcomeUnknown, $"operation {at}");
                    Assert.Equal(before, fs.ReadFile("db"));
                    await using WriteTransaction next = await db.BeginWriteAsync(None);
                    await MarkAsync(next, 4, 0x44);
                    await next.CommitAsync(None);
                    continue;
                }
                Assert.True(failed.OutcomeUnknown, $"operation {at}");
                await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
            }
            int written = fs.Operations;
            await using (await OpenAsync(fs, options)) { }
            byte[] image = fs.ReadFile("db")!;
            Assert.True(
                image.AsSpan().SequenceEqual(before) || Mark(image, PageSize, 2) == 0x22 && Mark(image, PageSize, 3) == 0x33,
                $"operation {at}"
            );
            Assert.True(written <= fs.Operations);
        }
    }

    [Fact]
    public async Task A_failed_rollback_leaves_the_engine_refusing_and_the_next_open_recovers()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using (SqliteDatabase db = await OpenAsync(fs, Options(cachePages: 2)))
        {
            WriteTransaction tx = await db.BeginWriteAsync(None);
            for (uint page = 2; page <= 5; page++)
                await MarkAsync(tx, page, 0xEE);
            Assert.NotEqual(before, fs.ReadFile("db"));
            fs.Fail(fs.Operations, FaultKind.IoError);

            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.RollbackAsync(None));

            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
            await tx.DisposeAsync();
        }
        await using (await OpenAsync(fs)) { }
        Assert.Equal(before, fs.ReadFile("db"));
    }

    [Fact]
    public async Task A_failed_spill_rolls_the_transaction_back_and_leaves_it_rollback_only()
    {
        int spillWrite;
        {
            FaultFileSystem dry = Fixture();
            await using SqliteDatabase db = await OpenAsync(dry, Options(cachePages: 2));
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await MarkAsync(tx, 2, 0x22);
            await MarkAsync(tx, 3, 0x33);
            int start = dry.Operations;
            await MarkAsync(tx, 4, 0x44);
            spillWrite = dry.Trace.First(op => op.Index >= start && Line(op) == "Write db @8192+4096").Index;
        }
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase engine = await OpenAsync(fs, Options(cachePages: 2));
        await using WriteTransaction transaction = await engine.BeginWriteAsync(None);
        await MarkAsync(transaction, 2, 0x22);
        await MarkAsync(transaction, 3, 0x33);
        fs.Fail(spillWrite, FaultKind.IoError);

        await Assert.ThrowsAsync<DatabaseConnectionException>(() => MarkAsync(transaction, 4, 0x44));

        Assert.True(transaction.IsRollbackOnly);
        Assert.Equal(before, fs.ReadFile("db"));
        Assert.False(await RollbackJournal.IsHotAsync(fs, "db-journal", None));
        await transaction.RollbackAsync(None);
        using ReadTransaction read = await engine.BeginReadAsync(None);
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await read.GetPageAsync(2, None));
    }
}

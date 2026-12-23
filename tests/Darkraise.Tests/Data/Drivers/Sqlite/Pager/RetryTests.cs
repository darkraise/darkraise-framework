using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D12's Windows retries on the journal: a sharing violation retried with a growing delay, and the retries spent.
public sealed class RetryTests
{
    private const int PageSize = 4096;

    private static FaultFileSystem Retrying()
    {
        var fs = new FaultFileSystem(retriesTransientErrors: true);
        fs.AddFile("db", SqliteFixtures.Bytes("page-4096.db"));
        return fs;
    }

    [Fact]
    public async Task A_journal_open_retries_a_sharing_violation()
    {
        FaultFileSystem fs = Retrying();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        // The journal is opened after D2's look at the change counter.
        fs.Fail(fs.Operations + 1, FaultKind.SharingViolation, repeat: 3);

        await MarkAsync(tx, 2, 0x22);
        await tx.CommitAsync(None);

        Assert.Equal(
            [TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(75)],
            fs.RetryDelays
        );
        Assert.Equal(0x22, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    [Fact]
    public async Task Spent_retries_fail_the_change()
    {
        FaultFileSystem fs = Retrying();
        await using SqliteDatabase db = await OpenAsync(fs);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        // The journal is opened after D2's look at the change counter.
        fs.Fail(fs.Operations + 1, FaultKind.SharingViolation, repeat: SqliteFileSystem.TransientRetries + 1);

        var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.GetWritablePageAsync(2, None));

        Assert.IsType<IOException>(failed.InnerException);
        Assert.Equal(SqliteFileSystem.TransientRetries, fs.RetryDelays.Count);
        Assert.True(tx.IsRollbackOnly);
    }

    [Fact]
    public async Task A_journal_the_commit_could_not_delete_is_cold_and_the_next_transaction_truncates_it()
    {
        int delete;
        {
            FaultFileSystem dry = Retrying();
            await using SqliteDatabase db = await OpenAsync(dry, Options(JournalMode.Delete));
            await using WriteTransaction tx = await db.BeginWriteAsync(None);
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
            delete = dry.Trace.Single(op => op.Kind == FileOperationKind.Delete).Index;
        }
        var warnings = new List<string>();
        FaultFileSystem fs = Retrying();
        fs.Fail(delete, FaultKind.SharingViolation, repeat: SqliteFileSystem.TransientRetries + 1);
        await using SqliteDatabase engine = await OpenAsync(fs, Options(JournalMode.Delete) with { Warning = warnings.Add });

        await using (WriteTransaction tx = await engine.BeginWriteAsync(None))
        {
            await MarkAsync(tx, 2, 0x22);
            await tx.CommitAsync(None);
        }

        Assert.Single(warnings);
        Assert.True(fs.Exists("db-journal"));
        Assert.False(await RollbackJournal.IsHotAsync(fs, "db-journal", None));
        int start = fs.Operations;
        await using (WriteTransaction next = await engine.BeginWriteAsync(None))
        {
            await MarkAsync(next, 3, 0x33);
            await next.CommitAsync(None);
        }
        List<string> trace = TraceFrom(fs, start);
        Assert.Equal("Truncate db-journal 0", trace[0]);
        Assert.Equal("Write db-journal @0+512", trace[1]);
        Assert.False(fs.Exists("db-journal"));
    }
}

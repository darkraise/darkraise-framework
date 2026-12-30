using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Pager;

// D8 in rollback mode: readers share, one writer works beside them, and its commit waits for them while holding new
// readers back.
public sealed class ConcurrencyTests
{
    private const int PageSize = 4096;
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(50);

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true.");
            await Task.Delay(1);
        }
    }

    [Fact]
    public async Task Readers_see_the_committed_pages_while_a_writer_changes_them()
    {
        FaultFileSystem fs = Fixture();
        byte[] before = fs.ReadFile("db")!;
        await using SqliteDatabase db = await OpenAsync(fs);
        using ReadTransaction first = await db.BeginReadAsync(None);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0xEE);
        using ReadTransaction second = await db.BeginReadAsync(None);

        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await first.GetPageAsync(2, None));
        Assert.Equal(before.AsSpan(PageSize, PageSize).ToArray(), await second.GetPageAsync(2, None));
        Assert.Equal(0xEE, (await tx.GetPageAsync(2, None))[100]);
    }

    [Fact]
    public async Task A_commit_waits_for_the_readers_and_holds_new_ones_back_until_it_is_done()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        ReadTransaction reader = await db.BeginReadAsync(None);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0xEE);

        Task commit = tx.CommitAsync(None).AsTask();
        await UntilAsync(() => db.Engine.Gate.IsPending);
        Task<ReadTransaction> late = db.BeginReadAsync(None).AsTask();
        await Task.Delay(20);
        Assert.False(commit.IsCompleted);
        Assert.False(late.IsCompleted);

        reader.Dispose();
        await commit;
        using ReadTransaction after = await late;
        Assert.Equal(0xEE, (await after.GetPageAsync(2, None))[100]);
    }

    [Fact]
    public async Task A_commit_that_readers_outlast_fails_as_busy_and_commits_when_retried()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options() with { BusyTimeout = Short });
        ReadTransaction reader = await db.BeginReadAsync(None);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0xEE);

        var busy = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await tx.CommitAsync(None));

        Assert.True(busy.IsTransient);
        Assert.False(db.Engine.Gate.IsPending);
        using (ReadTransaction other = await db.BeginReadAsync(None)) { }
        await MarkAsync(tx, 3, 0xDD);
        reader.Dispose();
        await tx.CommitAsync(None);
        byte[] image = fs.ReadFile("db")!;
        Assert.Equal(0xEE, Mark(image, PageSize, 2));
        Assert.Equal(0xDD, Mark(image, PageSize, 3));
    }

    [Fact]
    public async Task A_cancelled_commit_wait_leaves_the_transaction_open()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs);
        ReadTransaction reader = await db.BeginReadAsync(None);
        await using WriteTransaction tx = await db.BeginWriteAsync(None);
        await MarkAsync(tx, 2, 0xEE);
        using var cancel = new CancellationTokenSource();

        Task commit = tx.CommitAsync(cancel.Token).AsTask();
        await UntilAsync(() => db.Engine.Gate.IsPending);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => commit);

        reader.Dispose();
        await tx.CommitAsync(None);
        Assert.Equal(0xEE, Mark(fs.ReadFile("db")!, PageSize, 2));
    }

    [Fact]
    public async Task A_second_writer_waits_for_the_first_and_fails_as_busy_after_the_timeout()
    {
        FaultFileSystem fs = Fixture();
        await using SqliteDatabase db = await OpenAsync(fs, Options() with { BusyTimeout = Short });
        WriteTransaction first = await db.BeginWriteAsync(None);

        var busy = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
        Assert.True(busy.IsTransient);

        await first.RollbackAsync(None);
        await using WriteTransaction second = await db.BeginWriteAsync(None);
    }
}

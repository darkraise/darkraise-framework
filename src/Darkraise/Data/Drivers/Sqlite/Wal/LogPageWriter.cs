using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// A write transaction in WAL mode (D7): changed pages are appended to the log, the database file is not touched, and a
// rollback forgets the frames. As in SQLite, page 1 is written when it changed or the page count it states did. The
// engine cuts the forgotten frames from the log.
[Experimental("DRDATA001")]
internal sealed class LogPageWriter(
    PageStore store,
    WriteAheadLog log,
    SqliteFileSystem fileSystem,
    long subJournalMemoryBytes,
    Func<ValueTask> cutLog
) : PageWriter(store, fileSystem, subJournalMemoryBytes)
{
    private bool _changed;
    private bool _spilled;
    private KeyValuePair<uint, byte[]> _last;

    public override bool HasChanges => _changed;

    public override bool WritesDatabase => false;

    // A page changed before an open savepoint and not since goes to the sub-journal first: rolling back to the savepoint
    // forgets the frame written here.
    public override async ValueTask<bool> SpillAsync(CancellationToken cancellationToken)
    {
        foreach ((uint number, byte[] page) in Dirty)
            await SubJournalIfNeededAsync(number, page, cancellationToken).ConfigureAwait(false);
        await log.EnsureRunAsync(cancellationToken).ConfigureAwait(false);
        await log.AppendAsync(TakeStamped(), 0, cancellationToken).ConfigureAwait(false);
        Dirty.Clear();
        _spilled = true;
        return false;
    }

    // Every frame but the one that ends the commit.
    public override async ValueTask PrepareCommitAsync(CancellationToken cancellationToken)
    {
        if (_spilled || Dirty.Count == 0 || PageCount != OriginalPageCount)
            await GetWritableAsync(1, cancellationToken).ConfigureAwait(false);
        List<KeyValuePair<uint, byte[]>> pages = TakeStamped();
        _last = pages[^1];
        pages.RemoveAt(pages.Count - 1);
        await log.EnsureRunAsync(cancellationToken).ConfigureAwait(false);
        await log.AppendAsync(pages, 0, cancellationToken).ConfigureAwait(false);
    }

    public override async ValueTask FinalizeAsync(CancellationToken cancellationToken)
    {
        await log.AppendAsync([_last], PageCount, cancellationToken).ConfigureAwait(false);
        await log.SyncAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Publish() =>
        log.Publish(Dirty.TryGetValue(1, out byte[]? one) ? DatabaseHeader.Parse(one) : Store.Header, PageCount);

    public override async ValueTask RollbackAsync(CancellationToken cancellationToken)
    {
        if (log.AbandonAll())
            await cutLog().ConfigureAwait(false);
    }

    protected override ValueTask BeginChangesAsync(CancellationToken cancellationToken)
    {
        _changed = true;
        return ValueTask.CompletedTask;
    }

    protected override ValueTask<bool> TryJournalAsync(uint number, byte[] content, CancellationToken cancellationToken) =>
        new(false);

    protected override ValueTask<byte[]> ReadCurrentAsync(uint number, CancellationToken cancellationToken)
    {
        if (log.Find(number) is var frame and not 0)
            return log.GetFrameAsync(frame, number, cancellationToken);
        return number <= Store.PageCount ? Store.GetPageAsync(number, cancellationToken) : new(new byte[PageSize]);
    }

    protected override Savepoint NewSavepoint(string name, int subRecord) =>
        new LogSavepoint(name, PageCount, subRecord, log.Position);

    protected override ValueTask RestoreAsync(Savepoint savepoint, HashSet<uint> done, CancellationToken cancellationToken)
    {
        log.AbandonAfter(((LogSavepoint)savepoint).Position);
        return ValueTask.CompletedTask;
    }

    private sealed record LogSavepoint(string Name, uint PageCount, int SubRecord, LogPosition Position)
        : Savepoint(Name, PageCount, SubRecord);
}

using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// A write transaction in rollback mode (D5): a page is journaled before its first change, if it existed when the
// transaction began, and changed pages go into the database file once the journal is durable. The engine's check runs
// before every write to the journal that precedes a spill or the commit (D2).
[Experimental("DRDATA001")]
internal sealed class JournalPageWriter(
    PageStore store,
    RollbackJournal journal,
    SqliteFileSystem fileSystem,
    long subJournalMemoryBytes,
    Func<CancellationToken, ValueTask> checkBeforeJournal
) : PageWriter(store, fileSystem, subJournalMemoryBytes)
{
    private readonly HashSet<uint> _journaled = [];
    private readonly HashSet<uint> _spilled = [];
    private readonly List<(uint Page, long Offset)> _records = [];

    // Some page of the transaction may be in the database file: a rollback writes the original pages back.
    private bool _hasWrittenDatabase;

    public override bool HasChanges => journal.IsActive;

    public override bool WritesDatabase => true;

    // The commit truncates the file before its commit point, so every dropped page the file held is journaled first: a
    // rollback has to write it back.
    public override async ValueTask SetPageCountAsync(uint count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, PageCount);
        for (uint number = count + 1; number <= Math.Min(PageCount, OriginalPageCount); number++)
        {
            if (number != Store.LockBytePage)
                await GetWritableAsync(number, cancellationToken).ConfigureAwait(false);
        }
        await base.SetPageCountAsync(count, cancellationToken).ConfigureAwait(false);
    }

    // The journal is made durable first, and starts a new segment for the records that follow.
    public override async ValueTask<bool> SpillAsync(CancellationToken cancellationToken)
    {
        await journal.SyncAsync(newSegment: true, cancellationToken).ConfigureAwait(false);
        bool pageOne = Dirty.ContainsKey(1);
        await WritePagesAsync(cancellationToken).ConfigureAwait(false);
        foreach (uint number in Dirty.Keys)
        {
            _spilled.Add(number);
            Store.Invalidate(number);
        }
        Dirty.Clear();
        return pageOne;
    }

    // In D5's order: page 1 stamped, the journal made durable, the pages written and the database synced.
    public override async ValueTask PrepareCommitAsync(CancellationToken cancellationToken)
    {
        await GetWritableAsync(1, cancellationToken).ConfigureAwait(false);
        await journal.SyncAsync(newSegment: false, cancellationToken).ConfigureAwait(false);
        await WritePagesAsync(cancellationToken).ConfigureAwait(false);
        await CutAndSyncAsync(PageCount, cancellationToken).ConfigureAwait(false);
    }

    public override ValueTask FinalizeAsync(CancellationToken cancellationToken) => journal.FinalizeAsync(cancellationToken);

    public override void Publish() => Store.Commit(Dirty, PageCount);

    // D5's rollback: when pages may have reached the file, every journaled page is written back, the file truncated to
    // the page count the transaction began with and synced; then the journal is finalized by the mode's commit point.
    public override async ValueTask RollbackAsync(CancellationToken cancellationToken)
    {
        if (_hasWrittenDatabase)
        {
            byte[] page = new byte[PageSize];
            foreach ((uint number, long offset) in _records)
            {
                await journal.ReadPageAsync(offset, page, cancellationToken).ConfigureAwait(false);
                await Store.File.WriteAsync((long)(number - 1) * PageSize, page, cancellationToken).ConfigureAwait(false);
            }
            await CutAndSyncAsync(OriginalPageCount, cancellationToken).ConfigureAwait(false);
            Store.ClearCache();
        }
        if (journal.IsActive)
            await journal.FinalizeAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async ValueTask BeginChangesAsync(CancellationToken cancellationToken)
    {
        if (journal.IsActive)
            return;
        await checkBeforeJournal(cancellationToken).ConfigureAwait(false);
        await journal.BeginAsync(PageSize, OriginalPageCount, cancellationToken).ConfigureAwait(false);
    }

    protected override async ValueTask<bool> TryJournalAsync(uint number, byte[] content, CancellationToken cancellationToken)
    {
        if (number > OriginalPageCount || !_journaled.Add(number))
            return false;
        try
        {
            await checkBeforeJournal(cancellationToken).ConfigureAwait(false);
            _records.Add((number, await journal.AppendAsync(number, content, cancellationToken).ConfigureAwait(false)));
            return true;
        }
        catch
        {
            _journaled.Remove(number);
            throw;
        }
    }

    protected override ValueTask<byte[]> ReadCurrentAsync(uint number, CancellationToken cancellationToken)
    {
        if (_spilled.Contains(number))
            return Store.ReadUncachedAsync(number, cancellationToken);
        if (number <= Store.PageCount)
            return Store.GetPageAsync(number, cancellationToken);
        return new(number == 1 ? Store.NewPageOne() : new byte[PageSize]);
    }

    protected override Savepoint NewSavepoint(string name, int subRecord) =>
        new JournalSavepoint(name, PageCount, subRecord, _records.Count);

    // The pages journaled since the savepoint opened: the journal holds their content from before it.
    protected override async ValueTask RestoreAsync(Savepoint savepoint, HashSet<uint> done, CancellationToken cancellationToken)
    {
        for (int i = ((JournalSavepoint)savepoint).Record; i < _records.Count; i++)
        {
            (uint number, long offset) = _records[i];
            if (number > PageCount || !done.Add(number))
                continue;
            byte[] page = new byte[PageSize];
            await journal.ReadPageAsync(offset, page, cancellationToken).ConfigureAwait(false);
            Dirty[number] = page;
        }
    }

    private async ValueTask WritePagesAsync(CancellationToken cancellationToken)
    {
        List<KeyValuePair<uint, byte[]>> pages = TakeStamped();
        _hasWrittenDatabase = true;
        foreach ((uint number, byte[] page) in pages)
            await Store.File.WriteAsync((long)(number - 1) * PageSize, page, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask CutAndSyncAsync(uint pageCount, CancellationToken cancellationToken)
    {
        long size = (long)pageCount * PageSize;
        if (await Store.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) > size)
            await Store.File.TruncateAsync(size, cancellationToken).ConfigureAwait(false);
        await Store.File.SyncAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record JournalSavepoint(string Name, uint PageCount, int SubRecord, int Record)
        : Savepoint(Name, PageCount, SubRecord);
}

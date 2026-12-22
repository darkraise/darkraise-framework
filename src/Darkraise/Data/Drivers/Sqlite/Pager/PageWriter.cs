using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// One write transaction at the page level (D5, D6, D7). Changed pages are copies kept in memory until a spill or the
// commit writes them: into the database file behind a rollback journal (JournalPageWriter), or into the write-ahead log
// (LogPageWriter). Inside a savepoint a page is copied to the sub-journal before its first change there, unless the
// rollback journal already holds its content from before the savepoint. The engine (WriteTransaction) holds the locks,
// runs D2's checks and sorts failures as D13 says; this class only does the page work, in the order the engine calls it.
[Experimental("DRDATA001")]
internal abstract class PageWriter : IDisposable
{
    private readonly SubJournal _subJournal;
    private readonly List<Savepoint> _savepoints = [];

    protected PageWriter(PageStore store, SqliteFileSystem fileSystem, long subJournalMemoryBytes)
    {
        Store = store;
        _subJournal = new SubJournal(fileSystem, store.PageSize, subJournalMemoryBytes);
        OriginalPageCount = store.PageCount;
        // A new file's page 1 exists in memory before its first commit, as SQLite treats it.
        PageCount = Math.Max(1, store.PageCount);
        NewChangeCounter = store.Header.ChangeCounter + 1;
    }

    public uint PageCount { get; private set; }

    public int PageSize => Store.PageSize;

    public int DirtyPages => Dirty.Count;

    // The transaction changed something, so the commit writes.
    public abstract bool HasChanges { get; }

    // A spill and the commit write the database file, which readers must have left (D8).
    public abstract bool WritesDatabase { get; }

    public uint NewChangeCounter { get; }

    protected PageStore Store { get; }

    protected uint OriginalPageCount { get; }

    protected Dictionary<uint, byte[]> Dirty { get; } = [];

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<byte[]>(cancellationToken);
        CheckNumber(number);
        return Dirty.TryGetValue(number, out byte[]? page) ? new(page) : ReadCurrentAsync(number, cancellationToken);
    }

    // The page to change in place. Call it before every change: a savepoint opened since the last call needs the
    // content first.
    public async ValueTask<byte[]> GetWritableAsync(uint number, CancellationToken cancellationToken)
    {
        CheckNumber(number);
        await BeginChangesAsync(cancellationToken).ConfigureAwait(false);
        bool dirty = Dirty.TryGetValue(number, out byte[]? page);
        page ??= await ReadCurrentAsync(number, cancellationToken).ConfigureAwait(false);
        if (await TryJournalAsync(number, page, cancellationToken).ConfigureAwait(false))
        {
            foreach (Savepoint savepoint in _savepoints)
                savepoint.Pages.Add(number);
        }
        else
        {
            await SubJournalIfNeededAsync(number, page, cancellationToken).ConfigureAwait(false);
        }
        if (!dirty)
        {
            page = page.ToArray();
            Dirty[number] = page;
        }
        return page;
    }

    // Grows the database by one zeroed page, never the lock-byte page, and returns its number.
    public async ValueTask<uint> AllocateAsync(CancellationToken cancellationToken)
    {
        uint number = PageCount + 1;
        if (number == Store.LockBytePage)
            number++;
        if (number >= uint.MaxValue)
            throw SqliteFormat.Malformed("the database is full");
        uint previous = PageCount;
        PageCount = number;
        try
        {
            byte[] page = await GetWritableAsync(number, cancellationToken).ConfigureAwait(false);
            page.AsSpan().Clear();
        }
        catch
        {
            PageCount = previous;
            throw;
        }
        return number;
    }

    // Shrinks the database; the file is truncated at the commit, or at the checkpoint that copies it.
    public virtual async ValueTask SetPageCountAsync(uint count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, PageCount);
        await BeginChangesAsync(cancellationToken).ConfigureAwait(false);
        foreach (uint number in Dirty.Keys.Where(n => n > count).Order().ToArray())
        {
            await SubJournalIfNeededAsync(number, Dirty[number], cancellationToken).ConfigureAwait(false);
            Dirty.Remove(number);
        }
        PageCount = count;
    }

    public void OpenSavepoint(string name) => _savepoints.Add(NewSavepoint(name, _subJournal.Count));

    public bool HasSavepoint(string name) => Find(name) >= 0;

    // Every page back to its content when the savepoint opened; the savepoint stays open and the inner ones close.
    public async ValueTask RollbackToAsync(string name, CancellationToken cancellationToken)
    {
        int index = Find(name);
        _savepoints.RemoveRange(index + 1, _savepoints.Count - index - 1);
        Savepoint savepoint = _savepoints[index];
        foreach (uint number in Dirty.Keys.Where(n => n > savepoint.PageCount).ToArray())
            Dirty.Remove(number);
        PageCount = savepoint.PageCount;
        var done = new HashSet<uint>();
        await RestoreAsync(savepoint, done, cancellationToken).ConfigureAwait(false);
        for (int i = savepoint.SubRecord; i < _subJournal.Count; i++)
        {
            (uint number, byte[] page) = await _subJournal.ReadAsync(i, cancellationToken).ConfigureAwait(false);
            if (number <= PageCount && done.Add(number))
                Dirty[number] = page;
        }
    }

    // Closes the savepoint and every one inside it, keeping their changes.
    public void Release(string name)
    {
        int index = Find(name);
        _savepoints.RemoveRange(index, _savepoints.Count - index);
        if (_savepoints.Count == 0)
            _subJournal.Truncate(0);
    }

    // Writes the changed pages before the commit, to free their memory. True when page 1, and so the change counter,
    // reached the database file.
    public abstract ValueTask<bool> SpillAsync(CancellationToken cancellationToken);

    // The commit's steps before its commit point.
    public abstract ValueTask PrepareCommitAsync(CancellationToken cancellationToken);

    // The commit point (D5, D7).
    public abstract ValueTask FinalizeAsync(CancellationToken cancellationToken);

    // The commit is durable: reads that start now see it.
    public abstract void Publish();

    public abstract ValueTask RollbackAsync(CancellationToken cancellationToken);

    public void Dispose() => _subJournal.Dispose();

    // Called before every change; the first call prepares what the transaction writes to.
    protected abstract ValueTask BeginChangesAsync(CancellationToken cancellationToken);

    // Records the page's content before the transaction; false when that is not needed or already done.
    protected abstract ValueTask<bool> TryJournalAsync(uint number, byte[] content, CancellationToken cancellationToken);

    // The page as the transaction last wrote it, or as the last commit left it.
    protected abstract ValueTask<byte[]> ReadCurrentAsync(uint number, CancellationToken cancellationToken);

    protected abstract Savepoint NewSavepoint(string name, int subRecord);

    // Puts back what the sub-journal does not hold, adding each page it restores to `done`.
    protected abstract ValueTask RestoreAsync(Savepoint savepoint, HashSet<uint> done, CancellationToken cancellationToken);

    protected async ValueTask SubJournalIfNeededAsync(uint number, byte[] content, CancellationToken cancellationToken)
    {
        if (!_savepoints.Any(s => number <= s.PageCount && !s.Pages.Contains(number)))
            return;
        await _subJournal.AppendAsync(number, content, cancellationToken).ConfigureAwait(false);
        foreach (Savepoint savepoint in _savepoints)
            savepoint.Pages.Add(number);
    }

    // The changed pages still part of the database, in page order, page 1 stamped with the new change counter and the
    // page count.
    protected List<KeyValuePair<uint, byte[]>> TakeStamped()
    {
        if (Dirty.TryGetValue(1, out byte[]? one))
        {
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(24), NewChangeCounter);
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(28), PageCount);
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(92), NewChangeCounter);
        }
        return [.. Dirty.Where(page => page.Key <= PageCount).OrderBy(page => page.Key)];
    }

    private void CheckNumber(uint number)
    {
        if (number == 0 || number > PageCount)
            throw SqliteFormat.Malformed("a page number is past the end of the file");
    }

    private int Find(string name) =>
        _savepoints.FindLastIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    protected record Savepoint(string Name, uint PageCount, int SubRecord)
    {
        // The pages whose content from before the savepoint is recorded.
        public HashSet<uint> Pages { get; } = [];
    }
}

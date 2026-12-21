using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// One write transaction at the page level (D5, D6). A page is journaled before its first change, if it existed when
// the transaction began; inside a savepoint a page is copied to the sub-journal before its first change there, unless
// the main journal already holds its content from before the savepoint. Changed pages are copies kept in memory until
// a spill or the commit writes them. The engine (WriteTransaction) holds the locks, runs D2's checks and sorts failures
// as D13 says; this class only does the page work, in the order the engine calls it.
[Experimental("DRDATA001")]
internal sealed class PageWriter : IDisposable
{
    private readonly PageStore _store;
    private readonly RollbackJournal _journal;
    private readonly SubJournal _subJournal;
    private readonly Dictionary<uint, byte[]> _dirty = [];
    private readonly HashSet<uint> _journaled = [];
    private readonly HashSet<uint> _spilled = [];
    private readonly List<(uint Page, long Offset)> _records = [];
    private readonly List<Savepoint> _savepoints = [];
    private readonly uint _originalPageCount;

    public PageWriter(PageStore store, RollbackJournal journal, SqliteFileSystem fileSystem, long subJournalMemoryBytes)
    {
        _store = store;
        _journal = journal;
        _subJournal = new SubJournal(fileSystem, store.PageSize, subJournalMemoryBytes);
        _originalPageCount = store.PageCount;
        // A new file's page 1 exists in memory before its first commit, as SQLite treats it.
        PageCount = Math.Max(1, store.PageCount);
        NewChangeCounter = store.Header.ChangeCounter + 1;
    }

    public uint PageCount { get; private set; }

    public int PageSize => _store.PageSize;

    public int DirtyPages => _dirty.Count;

    // The transaction changed something, so the commit writes and advances the change counter.
    public bool HasChanges => _journal.IsActive;

    // Some page of the transaction may be in the database file: a rollback writes the original pages back.
    public bool HasWrittenDatabase { get; private set; }

    public uint NewChangeCounter { get; }

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        CheckNumber(number);
        return _dirty.TryGetValue(number, out byte[]? page) ? new(page) : ReadCurrentAsync(number, cancellationToken);
    }

    // The page to change in place. Call it before every change: a savepoint opened since the last call needs the
    // content first.
    public async ValueTask<byte[]> GetWritableAsync(uint number, CancellationToken cancellationToken)
    {
        CheckNumber(number);
        await EnsureJournalAsync(cancellationToken).ConfigureAwait(false);
        bool dirty = _dirty.TryGetValue(number, out byte[]? page);
        page ??= await ReadCurrentAsync(number, cancellationToken).ConfigureAwait(false);
        if (number <= _originalPageCount && _journaled.Add(number))
        {
            long offset;
            try
            {
                offset = await _journal.AppendAsync(number, page, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _journaled.Remove(number);
                throw;
            }
            _records.Add((number, offset));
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
            _dirty[number] = page;
        }
        return page;
    }

    // Grows the database by one zeroed page, never the lock-byte page, and returns its number.
    public async ValueTask<uint> AllocateAsync(CancellationToken cancellationToken)
    {
        uint number = PageCount + 1;
        if (number == _store.LockBytePage)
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

    // Shrinks the database; the file is truncated at the commit, before its commit point, so every dropped page the
    // file held is journaled first: a rollback has to write it back.
    public async ValueTask SetPageCountAsync(uint count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, PageCount);
        await EnsureJournalAsync(cancellationToken).ConfigureAwait(false);
        for (uint number = count + 1; number <= Math.Min(PageCount, _originalPageCount); number++)
        {
            if (number != _store.LockBytePage)
                await GetWritableAsync(number, cancellationToken).ConfigureAwait(false);
        }
        foreach (uint number in _dirty.Keys.Where(n => n > count).Order().ToArray())
        {
            await SubJournalIfNeededAsync(number, _dirty[number], cancellationToken).ConfigureAwait(false);
            _dirty.Remove(number);
        }
        PageCount = count;
    }

    public void OpenSavepoint(string name) => _savepoints.Add(new Savepoint(name, PageCount, _records.Count, _subJournal.Count));

    public bool HasSavepoint(string name) => Find(name) >= 0;

    // Every page back to its content when the savepoint opened; the savepoint stays open and the inner ones close.
    public async ValueTask RollbackToAsync(string name, CancellationToken cancellationToken)
    {
        int index = Find(name);
        _savepoints.RemoveRange(index + 1, _savepoints.Count - index - 1);
        Savepoint savepoint = _savepoints[index];
        foreach (uint number in _dirty.Keys.Where(n => n > savepoint.PageCount).ToArray())
            _dirty.Remove(number);
        PageCount = savepoint.PageCount;
        var done = new HashSet<uint>();
        for (int i = savepoint.Record; i < _records.Count; i++)
        {
            (uint number, long offset) = _records[i];
            if (number > PageCount || !done.Add(number))
                continue;
            byte[] page = new byte[PageSize];
            await _journal.ReadPageAsync(offset, page, cancellationToken).ConfigureAwait(false);
            _dirty[number] = page;
        }
        for (int i = savepoint.SubRecord; i < _subJournal.Count; i++)
        {
            (uint number, byte[] page) = await _subJournal.ReadAsync(i, cancellationToken).ConfigureAwait(false);
            if (number <= PageCount && done.Add(number))
                _dirty[number] = page;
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

    // Writes the changed pages to the database file before the commit, after the journal is durable, and starts a new
    // journal segment for the records that follow. True when page 1, and so the change counter, reached the file.
    public async ValueTask<bool> SpillAsync(CancellationToken cancellationToken)
    {
        await _journal.SyncAsync(newSegment: true, cancellationToken).ConfigureAwait(false);
        bool pageOne = _dirty.ContainsKey(1);
        await WritePagesAsync(cancellationToken).ConfigureAwait(false);
        foreach (uint number in _dirty.Keys)
        {
            _spilled.Add(number);
            _store.Invalidate(number);
        }
        _dirty.Clear();
        return pageOne;
    }

    // The commit's steps before its commit point, in D5's order: page 1 stamped with the new change counter and page
    // count, the journal made durable, the pages written and the database synced.
    public async ValueTask PrepareCommitAsync(CancellationToken cancellationToken)
    {
        await GetWritableAsync(1, cancellationToken).ConfigureAwait(false);
        await _journal.SyncAsync(newSegment: false, cancellationToken).ConfigureAwait(false);
        await WritePagesAsync(cancellationToken).ConfigureAwait(false);
        long size = (long)PageCount * PageSize;
        if (await _store.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) > size)
            await _store.File.TruncateAsync(size, cancellationToken).ConfigureAwait(false);
        await _store.File.SyncAsync(cancellationToken).ConfigureAwait(false);
    }

    // The commit point (D5).
    public ValueTask FinalizeAsync(CancellationToken cancellationToken) => _journal.FinalizeAsync(cancellationToken);

    public void Publish() => _store.Commit(_dirty, PageCount);

    // D5's rollback: when pages may have reached the file, every journaled page is written back, the file truncated to
    // the page count the transaction began with and synced; then the journal is finalized by the mode's commit point.
    public async ValueTask RollbackAsync(CancellationToken cancellationToken)
    {
        if (HasWrittenDatabase)
        {
            byte[] page = new byte[PageSize];
            foreach ((uint number, long offset) in _records)
            {
                await _journal.ReadPageAsync(offset, page, cancellationToken).ConfigureAwait(false);
                await _store.File.WriteAsync((long)(number - 1) * PageSize, page, cancellationToken).ConfigureAwait(false);
            }
            long size = (long)_originalPageCount * PageSize;
            if (await _store.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) > size)
                await _store.File.TruncateAsync(size, cancellationToken).ConfigureAwait(false);
            await _store.File.SyncAsync(cancellationToken).ConfigureAwait(false);
            _store.ClearCache();
        }
        if (_journal.IsActive)
            await _journal.FinalizeAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _subJournal.Dispose();

    private async ValueTask EnsureJournalAsync(CancellationToken cancellationToken)
    {
        if (!_journal.IsActive)
            await _journal.BeginAsync(PageSize, _originalPageCount, cancellationToken).ConfigureAwait(false);
    }

    private ValueTask<byte[]> ReadCurrentAsync(uint number, CancellationToken cancellationToken)
    {
        if (_spilled.Contains(number))
            return _store.ReadUncachedAsync(number, cancellationToken);
        if (number <= _store.PageCount)
            return _store.GetPageAsync(number, cancellationToken);
        return new(number == 1 ? _store.NewPageOne() : new byte[PageSize]);
    }

    private async ValueTask SubJournalIfNeededAsync(uint number, byte[] content, CancellationToken cancellationToken)
    {
        if (!_savepoints.Any(s => number <= s.PageCount && !s.Pages.Contains(number)))
            return;
        await _subJournal.AppendAsync(number, content, cancellationToken).ConfigureAwait(false);
        foreach (Savepoint savepoint in _savepoints)
            savepoint.Pages.Add(number);
    }

    private async ValueTask WritePagesAsync(CancellationToken cancellationToken)
    {
        if (_dirty.TryGetValue(1, out byte[]? one))
        {
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(24), NewChangeCounter);
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(28), PageCount);
            BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan(92), NewChangeCounter);
        }
        HasWrittenDatabase = true;
        foreach (uint number in _dirty.Keys.Where(n => n <= PageCount).Order())
        {
            await _store.File.WriteAsync((long)(number - 1) * PageSize, _dirty[number], cancellationToken).ConfigureAwait(false);
        }
    }

    private void CheckNumber(uint number)
    {
        if (number == 0 || number > PageCount)
            throw SqliteFormat.Malformed("a page number is past the end of the file");
    }

    private int Find(string name) =>
        _savepoints.FindLastIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private sealed record Savepoint(string Name, uint PageCount, int Record, int SubRecord)
    {
        public HashSet<uint> Pages { get; } = [];
    }
}

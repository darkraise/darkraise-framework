using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// The write-ahead log of a writable engine (D7). The index lives in this process only, as SQLite keeps it in exclusive
// locking mode. The engine's write gate admits one caller at a time to everything that writes; readers enter and leave
// beside it. A commit appends its frames, the last one stating the page count, and syncs the log. A checkpoint copies
// frames into the database file, and once the file holds them all and no reader needs the log, the next append starts a
// new run from the front.
[Experimental("DRDATA001")]
internal sealed class WriteAheadLog : IDisposable
{
    private const int WriteBytes = 256 * 1024;
    private const long Unknown = -1;

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly PageStore _store;
    private readonly SqliteFile _file;
    private readonly string _path;
    private readonly List<uint> _readers = [];

    // The run frames are appended to; both null until the next append writes a header.
    private WalHeader? _run;
    private WalIndex? _index;

    // The last header known, whose salts the next one moves on from.
    private WalHeader? _last;
    private uint _committed;
    private uint _appended;
    private uint _copied;
    private uint _committedPageCount;
    private WalChecksum _committedChecksum;
    private WalChecksum _checksum;

    // What D2's check expects through the path. The length is unknown while a write runs and after one failed; the tail
    // is null while the header is written and when the file has none.
    private long _length;
    private volatile Tail? _tail;

    private WriteAheadLog(PageStore store, SqliteFile file, string path, ScannedLog? found, long length)
    {
        _store = store;
        _file = file;
        _path = path;
        _length = length;
        _last = found?.Header;
        if (_last is not null)
            _tail = new Tail(_last, found!.Mark, found.Checksum, null);
        if (found is not { Mark: > 0 })
            return;
        _run = found.Header;
        _index = found.Index;
        _committed = _appended = found.Mark;
        _committedPageCount = found.PageCount;
        _checksum = _committedChecksum = found.Checksum;
    }

    // The committed frames of the current run, and how many of them the database file holds.
    public uint Frames => _committed;

    public uint CopiedFrames => _copied;

    public bool IsEmpty => Volatile.Read(ref _length) == 0;

    public LogPosition Position => new(_appended - _committed, _checksum);

    public static async ValueTask<WriteAheadLog> OpenAsync(
        PageStore store,
        SqliteFile file,
        string path,
        ScannedLog? found,
        CancellationToken cancellationToken
    ) => new(store, file, path, found, await file.GetLengthAsync(cancellationToken).ConfigureAwait(false));

    // An empty log for a database entering WAL mode; what an unrelated log left at the path is emptied first.
    public static async ValueTask<WriteAheadLog> CreateAsync(PageStore store, string path, CancellationToken cancellationToken)
    {
        SqliteFile file = await store
            .File.FileSystem.OpenAsync(path, SqliteOpenMode.ReadWriteCreate, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await EmptyFileAsync(file, cancellationToken).ConfigureAwait(false);
            return new WriteAheadLog(store, file, path, null, 0);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public static async ValueTask EmptyFileAsync(SqliteFile file, CancellationToken cancellationToken)
    {
        if (await file.GetLengthAsync(cancellationToken).ConfigureAwait(false) == 0)
            return;
        await file.TruncateAsync(0, cancellationToken).ConfigureAwait(false);
        await file.SyncAsync(cancellationToken).ConfigureAwait(false);
    }

    // The last commit, held for a reader until ExitRead. When the database file holds every frame the reader takes no
    // log, which leaves the next writer free to restart it.
    public Snapshot EnterRead()
    {
        lock (_gate)
        {
            Snapshot snapshot = _store.Current;
            if (_copied == _committed)
                snapshot = snapshot with { Log = null, Mark = 0 };
            _readers.Add(snapshot.Mark);
            return snapshot;
        }
    }

    public void ExitRead(Snapshot snapshot)
    {
        lock (_gate)
            _readers.Remove(snapshot.Mark);
    }

    // The frame that holds the page as the write transaction last left it; zero when the log does not hold it.
    public uint Find(uint page) => _index?.Find(page, uint.MaxValue) ?? 0;

    public ValueTask<byte[]> GetFrameAsync(uint frame, uint page, CancellationToken cancellationToken) =>
        PageStore.GetFrameAsync(_store.Current.Cache, _index!, frame, page, cancellationToken);

    // Before a transaction's first frame: a new run when there is none, or when the database file holds all of this one
    // and no reader needs it. The header is synced before any frame, because a frame that reached the disk under the old
    // header would leave a log that plays older pages back over the database.
    public async ValueTask EnsureRunAsync(CancellationToken cancellationToken)
    {
        if (_run is not null && (_committed == 0 || !TryEndRun()))
            return;
        WalHeader header = _last?.PageSize == _store.PageSize ? _last.Next() : WalHeader.First(_store.PageSize);
        _last = header;
        await WriteAsync(0, header.ToBytes(), header, cancellationToken).ConfigureAwait(false);
        await _file.SyncAsync(cancellationToken).ConfigureAwait(false);
        _run = header;
        _index = new WalIndex(_file, header, verify: false);
        _checksum = _committedChecksum = header.Checksum;
    }

    // Appends the pages to the run, none of them visible to a reader before Publish. With a page count the last one ends
    // a commit.
    public async ValueTask AppendAsync(
        IReadOnlyList<KeyValuePair<uint, byte[]>> pages,
        uint commitPageCount,
        CancellationToken cancellationToken
    )
    {
        int size = WalFrame.Size(_store.PageSize);
        int perWrite = Math.Max(1, WriteBytes / size);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Min(perWrite, pages.Count) * size);
        try
        {
            for (int start = 0; start < pages.Count; start += perWrite)
            {
                int count = Math.Min(perWrite, pages.Count - start);
                WalChecksum running = _checksum;
                for (int i = 0; i < count; i++)
                {
                    (uint page, byte[] content) = pages[start + i];
                    uint pageCount = start + i == pages.Count - 1 ? commitPageCount : 0;
                    running = WalFrame.Write(buffer.AsSpan(i * size, size), _run!, page, pageCount, content, running);
                }
                long offset = WalFrame.Offset(_appended + 1, _store.PageSize);
                // Set before the write, since a failed one may have reached the file.
                if (_appended == _committed)
                    _tail = _tail! with { OwnNext = buffer.AsSpan(0, WalFrame.HeaderSize).ToArray() };
                await WriteAsync(offset, buffer.AsMemory(0, count * size), null, cancellationToken).ConfigureAwait(false);
                _checksum = running;
                for (int i = 0; i < count; i++)
                {
                    // The cache may still hold a page under this frame's number, from an earlier run or an abandoned
                    // transaction; this replaces it before anyone looks the frame up.
                    (uint page, byte[] content) = pages[start + i];
                    _index!.Add(page);
                    _store.Current.Cache.Add(PageCache.Frame(++_appended), content);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public ValueTask SyncAsync(CancellationToken cancellationToken) => _file.SyncAsync(cancellationToken);

    // The appended frames are a durable commit: readers that start now see it.
    public void Publish(DatabaseHeader header, uint pageCount)
    {
        lock (_gate)
        {
            _committed = _appended;
            _committedChecksum = _checksum;
            _committedPageCount = pageCount;
            _tail = new Tail(_run!, _committed, _committedChecksum, null);
            _store.Publish(_store.Current with { Header = header, PageCount = pageCount, Log = _index, Mark = _committed });
        }
    }

    // Forgets every frame of the write transaction, which ends with it. False when it wrote none; otherwise they are
    // still in the file, where from now on they pass for no one's (HoldsForeignCommitAsync).
    public bool AbandonAll()
    {
        AbandonAfter(default);
        if (_tail is not { OwnNext: not null } tail)
            return false;
        _tail = tail with { OwnNext = null };
        return true;
    }

    // Ends the file at the last commit. Not synced: frames that come back in a crash still have no commit.
    public async ValueTask CutAsync(CancellationToken cancellationToken)
    {
        long end = WalFrame.Offset(_committed + 1, _store.PageSize);
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref _length, Unknown);
            await _file.TruncateAsync(end, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _length, end);
        }
        finally
        {
            _io.Release();
        }
    }

    // Forgets the frames the write transaction appended after the position; the next ones overwrite them. Nothing is
    // written: without a commit frame behind them they are no part of the database.
    public void AbandonAfter(LogPosition position)
    {
        _appended = _committed + position.Frames;
        _index?.RemoveAfter(_appended);
        _checksum = position.Frames == 0 ? _committedChecksum : position.Checksum;
    }

    // D7's checkpoint: the log synced, every page's newest frame that no reader is too old for copied into the database
    // file, the file cut to the last commit's size when that is all of them, and synced; only then do the frames count
    // as copied. A failure leaves them uncounted, so the next checkpoint copies them again.
    public async ValueTask CheckpointAsync(CancellationToken cancellationToken)
    {
        uint through = _committed;
        lock (_gate)
        {
            foreach (uint mark in _readers)
                through = Math.Min(through, mark == 0 ? _copied : mark);
        }
        if (through <= _copied)
            return;
        await _file.SyncAsync(cancellationToken).ConfigureAwait(false);
        PageCache cache = _store.Current.Cache;
        foreach ((uint page, uint frame) in _index!.Newest(_copied, through))
        {
            if (page > _committedPageCount)
                continue;
            if (!cache.TryGet(PageCache.Frame(frame), out byte[]? content))
                content = await _index.ReadAsync(frame, page, cancellationToken).ConfigureAwait(false);
            await _store.File.WriteAsync((long)(page - 1) * _store.PageSize, content, cancellationToken).ConfigureAwait(false);
            cache.Add(page, content);
        }
        long size = (long)_committedPageCount * _store.PageSize;
        if (through == _committed && await _store.File.GetLengthAsync(cancellationToken).ConfigureAwait(false) > size)
            await _store.File.TruncateAsync(size, cancellationToken).ConfigureAwait(false);
        await _store.File.SyncAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
            _copied = through;
    }

    // Checkpoints every frame, then cuts the log to nothing and syncs it, at the last close and when the database leaves
    // WAL mode. False when a reader still needs the log, which then stays for the next open to recover.
    public async ValueTask<bool> EmptyAsync(CancellationToken cancellationToken)
    {
        await CheckpointAsync(cancellationToken).ConfigureAwait(false);
        if (!TryEndRun())
            return false;
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref _length, Unknown);
            _tail = null;
            await EmptyFileAsync(_file, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _length, 0);
        }
        finally
        {
            _io.Release();
        }
        return true;
    }

    // D2: the path still names the file this engine appends to, as long and with the salts it last wrote, and no other
    // process has committed behind its last commit, which changes neither where an older run left the file longer. A
    // mismatch counts only when no write of this process is under way, so it is looked at again with the writes held
    // back.
    public async ValueTask<bool> IsUnchangedAsync(CancellationToken cancellationToken)
    {
        if (await MatchesAsync(cancellationToken).ConfigureAwait(false))
            return true;
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_length == Unknown)
                Volatile.Write(ref _length, await _file.GetLengthAsync(cancellationToken).ConfigureAwait(false));
            return await MatchesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _io.Release();
        }
    }

    public void Dispose()
    {
        _file.Dispose();
        _io.Dispose();
    }

    // Drops the run when the database file holds every frame of it and no reader or writer needs one.
    private bool TryEndRun()
    {
        lock (_gate)
        {
            if (_copied != _committed || _appended != _committed || _readers.Exists(mark => mark != 0))
                return false;
            _run = null;
            _index = null;
            _committed = _appended = _copied = 0;
            _store.Publish(_store.Current with { Log = null, Mark = 0 });
            return true;
        }
    }

    private async ValueTask WriteAsync(
        long offset,
        ReadOnlyMemory<byte> bytes,
        WalHeader? header,
        CancellationToken cancellationToken
    )
    {
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long length = _length;
            Volatile.Write(ref _length, Unknown);
            if (header is not null)
                _tail = null;
            await _file.WriteAsync(offset, bytes, cancellationToken).ConfigureAwait(false);
            if (header is not null)
                _tail = new Tail(header, 0, header.Checksum, null);
            if (length != Unknown)
                Volatile.Write(ref _length, Math.Max(length, offset + bytes.Length));
        }
        finally
        {
            _io.Release();
        }
    }

    private async ValueTask<bool> MatchesAsync(CancellationToken cancellationToken)
    {
        long expected = Volatile.Read(ref _length);
        Tail? tail = _tail;
        if (expected == Unknown)
            return false;
        try
        {
            using SqliteFile check = await _file
                .FileSystem.OpenAsync(_path, SqliteOpenMode.ReadOnly, cancellationToken)
                .ConfigureAwait(false);
            if (await check.GetLengthAsync(cancellationToken).ConfigureAwait(false) != expected)
                return false;
            if (tail is null)
                return true;
            byte[] bytes = await ScannedLog.ReadHeaderAsync(check, cancellationToken).ConfigureAwait(false);
            return WalHeader.TryParse(bytes, out WalHeader? found)
                && found == tail.Header
                && !await HoldsForeignCommitAsync(check, tail, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    // Whether a sound commit follows the last one this process knows. A transaction under way starts with the frame it
    // recorded; frames of one rolled back that could not be cut are read through, since another process may have written
    // the same ones and a commit behind them.
    private static async ValueTask<bool> HoldsForeignCommitAsync(SqliteFile file, Tail tail, CancellationToken cancellationToken)
    {
        int size = WalFrame.Size(tail.Header.PageSize);
        long offset = WalFrame.Offset(tail.Committed + 1, tail.Header.PageSize);
        byte[] next = new byte[WalFrame.HeaderSize];
        int read = await RollbackJournal.ReadFullyAsync(file, offset, next, cancellationToken).ConfigureAwait(false);
        if (read < next.Length || !WalFrame.HasSalts(next, tail.Header) || next.AsSpan().SequenceEqual(tail.OwnNext))
            return false;
        byte[] frame = new byte[size];
        WalChecksum running = tail.Checksum;
        for (; ; offset += size)
        {
            read = await RollbackJournal.ReadFullyAsync(file, offset, frame, cancellationToken).ConfigureAwait(false);
            if (read < size || !WalFrame.TryRead(frame, tail.Header, ref running, out _, out uint commitPageCount))
                return false;
            if (commitPageCount != 0)
                return true;
        }
    }

    // The run in the file up to its last commit, and the header of the frame the write transaction wrote right behind it.
    private sealed record Tail(WalHeader Header, uint Committed, WalChecksum Checksum, byte[]? OwnNext);
}

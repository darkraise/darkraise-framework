using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The pager's committed state: Current, the snapshot of the last commit, and pages of any snapshot through a bounded
// cache. A page handed out is never changed afterwards: a write transaction (PageWriter) changes copies, and its commit
// puts them in place. An empty file is a database with no pages whose page 1 exists only in memory, as SQLite treats it
// until the first commit.
[Experimental("DRDATA001")]
internal sealed class PageStore : IPageSource
{
    private readonly SqliteFile _file;
    private readonly int _newPageSize;
    private volatile Snapshot _current;
    private uint _lastMiss;

    private PageStore(SqliteFile file, PagerOptions options, int newPageSize, Snapshot current)
    {
        _file = file;
        Options = options;
        _newPageSize = newPageSize;
        _current = current;
    }

    public const int ReadAheadBytes = 128 * 1024;

    public SqliteFile File => _file;

    public Snapshot Current => _current;

    public DatabaseHeader Header => _current.Header;

    public uint PageCount => _current.PageCount;

    public PagerOptions Options { get; }

    public DatabaseLimits Limits => Options.Limits;

    public int PageSize => Header.PageSize;

    public int CachedPages => _current.Cache.Count;

    public int UsableSize => Header.UsableSize;

    // The page holding the first lock byte: never part of the database, and absent when the file is smaller.
    public uint LockBytePage => (uint)(Options.LockOffset / PageSize) + 1;

    public static ValueTask<PageStore> OpenAsync(
        SqliteFile file,
        PagerOptions options,
        int newPageSize,
        CancellationToken cancellationToken
    ) => OpenAsync(file, options, newPageSize, null, cancellationToken);

    // With a log that holds commits, the database is the file under those commits.
    public static async ValueTask<PageStore> OpenAsync(
        SqliteFile file,
        PagerOptions options,
        int newPageSize,
        ScannedLog? log,
        CancellationToken cancellationToken
    )
    {
        Snapshot current = await ReadSnapshotAsync(file, options, newPageSize, log, cancellationToken).ConfigureAwait(false);
        return new PageStore(file, options, newPageSize, current);
    }

    // A new current snapshot, with an empty cache, of what the file and the log hold now (D3); reads under way keep the
    // snapshot and the cache they have. SQLite cannot change the page size in WAL mode, and those reads depend on it.
    public async ValueTask ReloadAsync(ScannedLog? log, CancellationToken cancellationToken)
    {
        Snapshot now = await ReadSnapshotAsync(_file, Options, _newPageSize, log, cancellationToken).ConfigureAwait(false);
        if (now.Header.PageSize != PageSize)
            throw SqliteFormat.Malformed("the page size changed while the database was open");
        _current = now;
    }

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken) =>
        GetPageAsync(_current, number, cancellationToken);

    public ValueTask<byte[]> GetPageAsync(Snapshot snapshot, uint number, CancellationToken cancellationToken)
    {
        // Cached pages too, or a walk over them would never see its token.
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<byte[]>(cancellationToken);
        if (number == 1 && snapshot.PageCount == 0)
            return new(NewPageOne());
        if (number == 0 || number > snapshot.PageCount)
            throw SqliteFormat.Malformed("a page number is past the end of the file");
        if (snapshot.Log is { } log && log.Find(number, snapshot.Mark) is var frame and not 0)
            return GetFrameAsync(snapshot.Cache, log, frame, number, cancellationToken);
        if (snapshot.Cache.TryGet(number, out byte[]? cached))
            return new(cached);
        return ReadPageAsync(snapshot, number, cancellationToken);
    }

    // The page a frame of the log holds.
    public static ValueTask<byte[]> GetFrameAsync(
        PageCache cache,
        WalIndex log,
        uint frame,
        uint page,
        CancellationToken cancellationToken
    ) =>
        cache.TryGet(PageCache.Frame(frame), out byte[]? cached)
            ? new(cached)
            : ReadFrameAsync(cache, log, frame, page, cancellationToken);

    // The page as the file holds it now, past the committed page count too, through no cache: a spilled transaction's
    // writer reads its own pages so.
    public ValueTask<byte[]> ReadUncachedAsync(uint number, CancellationToken cancellationToken) =>
        ReadPageAsync(number, cache: null, cancellationToken);

    public void Invalidate(uint number) => _current.Cache.Remove(number);

    public void ClearCache() => _current.Cache.Clear();

    // A rollback-mode commit's pages replace the cached ones; page 1 carries the new header. A truncation drops the
    // whole cache.
    public void Commit(IReadOnlyDictionary<uint, byte[]> pages, uint pageCount)
    {
        PageCache cache = _current.Cache;
        if (pageCount < PageCount)
            cache.Clear();
        foreach ((uint number, byte[] data) in pages)
        {
            if (number <= pageCount)
                cache.Add(number, data);
        }
        _current = new Snapshot(DatabaseHeader.Parse(pages[1]), pageCount, null, 0, cache);
    }

    // The write-ahead log's commits, and its restarts.
    public void Publish(Snapshot snapshot) => _current = snapshot;

    private static async ValueTask<Snapshot> ReadSnapshotAsync(
        SqliteFile file,
        PagerOptions options,
        int newPageSize,
        ScannedLog? log,
        CancellationToken cancellationToken
    )
    {
        var cache = new PageCache(options.PageCachePages);
        long length = await file.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        if (length == 0)
            return new Snapshot(DatabaseHeader.ForNewFile(newPageSize), 0, null, 0, cache);
        if (log is { Mark: 0 })
            log = null;
        byte[] bytes;
        try
        {
            if (log?.Index!.Find(1, log.Mark) is { } frame and not 0)
            {
                bytes = await log.Index!.ReadAsync(frame, 1, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                bytes = new byte[DatabaseHeader.Size];
                int read = await ReadFullyAsync(file, 0, bytes, cancellationToken).ConfigureAwait(false);
                bytes = bytes[..read];
            }
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
        DatabaseHeader header = DatabaseHeader.Parse(bytes);
        long filePages = (length + header.PageSize - 1) / header.PageSize;
        if (filePages > uint.MaxValue - 1)
            throw SqliteFormat.Malformed("the file holds more pages than a database can");
        if (log is not null)
        {
            if (log.Header!.PageSize != header.PageSize)
                throw SqliteFormat.Malformed("the write-ahead log's page size is not the database's");
            // Each page a commit adds has a frame, but for the lock-byte page; SQLite's checkpoint refuses the same.
            if (log.PageCount > filePages + log.Mark + 1)
                throw SqliteFormat.Malformed("the write-ahead log states more pages than it and the file hold");
            filePages = log.PageCount;
        }
        uint pageCount = (uint)filePages;
        if (header.HasValidPageCount)
        {
            if (header.StatedPageCount > filePages)
                throw SqliteFormat.Malformed("the header states more pages than the file holds");
            pageCount = header.StatedPageCount;
        }
        return new Snapshot(header, pageCount, log?.Index, log?.Mark ?? 0, cache);
    }

    // A miss right after the last one reads ahead: the pages that follow, up to ReadAheadBytes, come in one read, so a
    // scan of pages laid out in order pays one read call for many pages. Only absent pages enter the cache, and only
    // pages of the committed database that this snapshot's log does not hold: a checkpoint may be writing the others.
    // While a spilled transaction's pages are in the file (rollback mode), the exclusive state keeps every reader out
    // (D8) and its writer reads those pages uncached, and its end drops the cache unless it commits them.
    private ValueTask<byte[]> ReadPageAsync(Snapshot snapshot, uint number, CancellationToken cancellationToken)
    {
        uint previous = _lastMiss;
        _lastMiss = number;
        uint run = Math.Min((uint)Math.Max(1, ReadAheadBytes / PageSize), snapshot.PageCount - number + 1);
        if (number != previous + 1 || run < 2)
            return ReadPageAsync(number, snapshot.Cache, cancellationToken);
        return ReadRunAsync(snapshot, number, run, cancellationToken);
    }

    private async ValueTask<byte[]> ReadRunAsync(Snapshot snapshot, uint number, uint run, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[run * PageSize];
        int read;
        try
        {
            read = await ReadFullyAsync(_file, (long)(number - 1) * PageSize, buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
        buffer.AsSpan(read).Clear();
        PageCache cache = snapshot.Cache;
        byte[] first = buffer.AsSpan(0, PageSize).ToArray();
        cache.Add(number, first);
        for (uint i = 1; i < run; i++)
        {
            uint page = number + i;
            if (!cache.Contains(page) && (snapshot.Log is null || snapshot.Log.Find(page, snapshot.Mark) == 0))
                cache.Add(page, buffer.AsSpan((int)(i * PageSize), PageSize).ToArray());
        }
        _lastMiss = number + run - 1;
        return first;
    }

    private async ValueTask<byte[]> ReadPageAsync(uint number, PageCache? cache, CancellationToken cancellationToken)
    {
        byte[] data = new byte[PageSize];
        long offset = (long)(number - 1) * PageSize;
        int read;
        try
        {
            read = await ReadFullyAsync(_file, offset, data, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
        // A page past the end of a file shorter than its header says reads as zeros, as SQLite reads it.
        data.AsSpan(read).Clear();
        cache?.Add(number, data);
        return data;
    }

    private static async ValueTask<byte[]> ReadFrameAsync(
        PageCache cache,
        WalIndex log,
        uint frame,
        uint page,
        CancellationToken cancellationToken
    )
    {
        try
        {
            byte[] data = await log.ReadAsync(frame, page, cancellationToken).ConfigureAwait(false);
            cache.Add(PageCache.Frame(frame), data);
            return data;
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
    }

    public byte[] NewPageOne()
    {
        byte[] data = new byte[PageSize];
        Header.WriteTo(data);
        int top = UsableSize;
        data[DatabaseHeader.Size] = 13;
        data[DatabaseHeader.Size + 5] = (byte)(top >> 8);
        data[DatabaseHeader.Size + 6] = (byte)top;
        return data;
    }

    private static async ValueTask<int> ReadFullyAsync(
        SqliteFile file,
        long offset,
        Memory<byte> buffer,
        CancellationToken cancellationToken
    )
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await file.ReadAsync(offset + total, buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }
}

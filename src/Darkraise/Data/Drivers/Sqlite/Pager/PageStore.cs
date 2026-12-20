using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The pager's committed state: the checked header, the page count, and pages through a bounded cache. A page handed out
// is never changed afterwards: a write transaction (PageWriter) changes copies and Commit puts them in place. An empty
// file is a database with no pages whose page 1 exists only in memory, as SQLite treats it until the first commit.
[Experimental("DRDATA001")]
internal sealed class PageStore : IPageSource
{
    private readonly SqliteFile _file;
    private readonly PageCache _cache;

    private PageStore(SqliteFile file, DatabaseHeader header, uint pageCount, PagerOptions options)
    {
        _file = file;
        Header = header;
        PageCount = pageCount;
        Options = options;
        _cache = new PageCache(options.PageCachePages);
    }

    public SqliteFile File => _file;

    public DatabaseHeader Header { get; private set; }

    public uint PageCount { get; private set; }

    public PagerOptions Options { get; }

    public DatabaseLimits Limits => Options.Limits;

    public int PageSize => Header.PageSize;

    public int CachedPages => _cache.Count;

    public int UsableSize => Header.UsableSize;

    // The page holding the first lock byte: never part of the database, and absent when the file is smaller.
    public uint LockBytePage => (uint)(Options.LockOffset / PageSize) + 1;

    public static async ValueTask<PageStore> OpenAsync(
        SqliteFile file,
        PagerOptions options,
        int newPageSize,
        CancellationToken cancellationToken
    )
    {
        long length = await file.GetLengthAsync(cancellationToken).ConfigureAwait(false);
        if (length == 0)
            return new PageStore(file, DatabaseHeader.ForNewFile(newPageSize), 0, options);
        byte[] bytes = new byte[DatabaseHeader.Size];
        int read;
        try
        {
            read = await ReadFullyAsync(file, 0, bytes, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw StorageErrors.Io(e);
        }
        DatabaseHeader header = DatabaseHeader.Parse(bytes.AsSpan(0, read));
        long filePages = (length + header.PageSize - 1) / header.PageSize;
        if (filePages > uint.MaxValue - 1)
            throw SqliteFormat.Malformed("the file holds more pages than a database can");
        uint pageCount = (uint)filePages;
        if (header.HasValidPageCount)
        {
            if (header.StatedPageCount > filePages)
                throw SqliteFormat.Malformed("the header states more pages than the file holds");
            pageCount = header.StatedPageCount;
        }
        return new PageStore(file, header, pageCount, options);
    }

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        if (number == 1 && PageCount == 0)
            return new(NewPageOne());
        if (number == 0 || number > PageCount)
            throw SqliteFormat.Malformed("a page number is past the end of the file");
        if (_cache.TryGet(number, out byte[]? cached))
            return new(cached);
        return ReadPageAsync(number, cancellationToken);
    }

    // The page as the file holds it now, past the committed page count too, through no cache: a spilled transaction's
    // writer reads its own pages so.
    public ValueTask<byte[]> ReadUncachedAsync(uint number, CancellationToken cancellationToken) =>
        ReadPageAsync(number, cache: false, cancellationToken);

    public void Invalidate(uint number) => _cache.Remove(number);

    public void ClearCache() => _cache.Clear();

    // A commit's pages replace the cached ones; page 1 carries the new header. A truncation drops the whole cache.
    public void Commit(IReadOnlyDictionary<uint, byte[]> pages, uint pageCount)
    {
        if (pageCount < PageCount)
            _cache.Clear();
        foreach ((uint number, byte[] data) in pages)
        {
            if (number <= pageCount)
                _cache.Add(number, data);
        }
        Header = DatabaseHeader.Parse(pages[1]);
        PageCount = pageCount;
    }

    private ValueTask<byte[]> ReadPageAsync(uint number, CancellationToken cancellationToken) =>
        ReadPageAsync(number, cache: true, cancellationToken);

    private async ValueTask<byte[]> ReadPageAsync(uint number, bool cache, CancellationToken cancellationToken)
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
        if (cache)
            _cache.Add(number, data);
        return data;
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

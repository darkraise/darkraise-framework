using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// A cell's whole payload: the local part, then each overflow page's usable bytes after its next-page number.
[Experimental("DRDATA001")]
internal static class Payload
{
    public static long OverflowPages(Cell cell, int usableSize) =>
        cell.HasOverflow ? (cell.PayloadSize - cell.LocalSize + usableSize - 5) / (usableSize - 4) : 0;

    public static async ValueTask<byte[]> ReadAsync(
        IPageSource store,
        BTreePage page,
        Cell cell,
        CancellationToken cancellationToken
    )
    {
        if (cell.PayloadSize > store.Limits.MaxRowBytes)
            throw SqliteFormat.TooLarge("a row");
        // Checked before the allocation: a chain cannot hold more pages than the file.
        if (OverflowPages(cell, store.UsableSize) > store.PageCount)
            throw SqliteFormat.Malformed("an overflow chain is longer than the file");
        byte[] payload = new byte[cell.PayloadSize];
        page.Data.AsSpan(cell.PayloadOffset, cell.LocalSize).CopyTo(payload);
        int filled = cell.LocalSize;
        uint next = cell.OverflowPage;
        int chunk = store.UsableSize - 4;
        var visited = new HashSet<uint>();
        while (filled < payload.Length)
        {
            if (next == 0)
                throw SqliteFormat.Malformed("an overflow chain ends early");
            if (!visited.Add(next))
                throw SqliteFormat.Malformed("an overflow chain loops");
            byte[] data = await store.GetPageAsync(next, cancellationToken).ConfigureAwait(false);
            int count = Math.Min(chunk, payload.Length - filled);
            data.AsSpan(4, count).CopyTo(payload.AsSpan(filled));
            filled += count;
            next = BinaryPrimitives.ReadUInt32BigEndian(data);
        }
        return payload;
    }
}

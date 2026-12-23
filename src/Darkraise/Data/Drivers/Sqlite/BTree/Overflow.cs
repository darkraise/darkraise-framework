using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Freelist;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// Overflow chains written and freed (fileformat2 §1.6): each page holds the next page's number, then usable - 4 bytes.
[Experimental("DRDATA001")]
internal static class Overflow
{
    // Writes the payload's bytes past its local part into new pages and returns the first one's number. A spill point
    // follows each page, which holds no page across it: the next page is allocated before this one is written.
    public static async ValueTask<uint> WriteAsync(
        WriteTransaction transaction,
        ReadOnlyMemory<byte> rest,
        CancellationToken cancellationToken
    )
    {
        int chunk = transaction.UsableSize - 4;
        uint first = await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false);
        uint current = first;
        int offset = 0;
        while (true)
        {
            int count = Math.Min(chunk, rest.Length - offset);
            uint next =
                offset + count < rest.Length
                    ? await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false)
                    : 0;
            byte[] page = await transaction.GetWritablePageAsync(current, cancellationToken).ConfigureAwait(false);
            BinaryPrimitives.WriteUInt32BigEndian(page, next);
            rest.Span.Slice(offset, count).CopyTo(page.AsSpan(4));
            page.AsSpan(4 + count).Clear();
            offset += count;
            await transaction.SpillIfNeededAsync(cancellationToken).ConfigureAwait(false);
            if (next == 0)
                return first;
            current = next;
        }
    }

    // Returns a cell's overflow pages to the freelist; the chain is as long as its payload says, never longer.
    public static async ValueTask FreeAsync(WriteTransaction transaction, Cell cell, CancellationToken cancellationToken)
    {
        if (!cell.HasOverflow)
            return;
        long pages = Payload.OverflowPages(cell, transaction.UsableSize);
        if (pages > transaction.PageCount)
            throw SqliteFormat.Malformed("an overflow chain is longer than the file");
        var visited = new HashSet<uint>();
        uint next = cell.OverflowPage;
        for (long i = 0; i < pages; i++)
        {
            if (next < 2 || next > transaction.PageCount)
                throw SqliteFormat.Malformed("an overflow chain names an invalid page");
            if (!visited.Add(next))
                throw SqliteFormat.Malformed("an overflow chain loops");
            byte[] data = await transaction.GetPageAsync(next, cancellationToken).ConfigureAwait(false);
            uint following = BinaryPrimitives.ReadUInt32BigEndian(data);
            await FreePages.FreeAsync(transaction, next, cancellationToken).ConfigureAwait(false);
            next = following;
        }
    }
}

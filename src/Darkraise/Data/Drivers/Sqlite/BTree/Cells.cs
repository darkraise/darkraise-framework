using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// Cells built for writing (fileformat2 §1.6), exactly as long as their content: a page pads a shorter one to four
// bytes as it places it. A payload past the page's local share goes to a new overflow chain first.
[Experimental("DRDATA001")]
internal static class Cells
{
    public static async ValueTask<byte[]> TableLeafAsync(
        WriteTransaction transaction,
        long rowid,
        byte[] record,
        CancellationToken cancellationToken
    )
    {
        int local = BTreePage.LocalPayload(record.Length, table: true, transaction.UsableSize);
        int head = Varint.Length(record.Length) + Varint.Length(rowid);
        bool overflow = local < record.Length;
        byte[] cell = new byte[head + local + (overflow ? 4 : 0)];
        int position = Varint.Write(cell, record.Length);
        position += Varint.Write(cell.AsSpan(position), rowid);
        record.AsSpan(0, local).CopyTo(cell.AsSpan(position));
        if (overflow)
        {
            uint first = await Overflow.WriteAsync(transaction, record.AsMemory(local), cancellationToken).ConfigureAwait(false);
            BinaryPrimitives.WriteUInt32BigEndian(cell.AsSpan(position + local), first);
        }
        return cell;
    }

    // An index leaf cell; an interior cell is the same with its left child's number in front.
    public static async ValueTask<byte[]> IndexLeafAsync(
        WriteTransaction transaction,
        byte[] key,
        CancellationToken cancellationToken
    )
    {
        int local = BTreePage.LocalPayload(key.Length, table: false, transaction.UsableSize);
        int head = Varint.Length(key.Length);
        bool overflow = local < key.Length;
        byte[] cell = new byte[head + local + (overflow ? 4 : 0)];
        Varint.Write(cell, key.Length);
        key.AsSpan(0, local).CopyTo(cell.AsSpan(head));
        if (overflow)
        {
            uint first = await Overflow.WriteAsync(transaction, key.AsMemory(local), cancellationToken).ConfigureAwait(false);
            BinaryPrimitives.WriteUInt32BigEndian(cell.AsSpan(head + local), first);
        }
        return cell;
    }
}

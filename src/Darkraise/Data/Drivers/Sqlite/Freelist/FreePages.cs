// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/btree.c (allocateBtreePage, freePage2)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Freelist;

// The freelist (fileformat2 §1.5): trunk pages chained from the header's first trunk, each holding the next trunk and
// its leaves; the header also counts every page on the list. A page is taken from the list before the file grows and is
// returned to it when freed; the file never shrinks, as SQLite leaves it without auto-vacuum. Allocation takes the
// first trunk's first leaf, moving the last leaf into its slot, or the trunk itself when it has none, as SQLite's
// allocateBtreePage does when it is not asked for a page near another. A trunk takes at most usable / 4 - 8 leaves,
// the bound SQLite keeps so that versions before 3.6.0 read the file.
[Experimental("DRDATA001")]
internal static class FreePages
{
    private const int FirstTrunkOffset = 32;
    private const int CountOffset = 36;

    // A zeroed page, from the freelist or past the end of the file.
    public static async ValueTask<uint> AllocateAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        byte[] one = await transaction.GetPageAsync(1, cancellationToken).ConfigureAwait(false);
        uint count = Read(one, CountOffset);
        if (count == 0)
            return await transaction.AllocatePageAsync(cancellationToken).ConfigureAwait(false);
        uint trunk = Read(one, FirstTrunkOffset);
        CheckPage(transaction, trunk);
        byte[] trunkPage = await transaction.GetPageAsync(trunk, cancellationToken).ConfigureAwait(false);
        uint leaves = ReadLeafCount(transaction, trunkPage);
        uint taken;
        if (leaves > 0)
        {
            taken = Read(trunkPage, 8);
            CheckPage(transaction, taken);
            byte[] writable = await transaction.GetWritablePageAsync(trunk, cancellationToken).ConfigureAwait(false);
            writable.AsSpan(4 + 4 * (int)leaves, 4).CopyTo(writable.AsSpan(8));
            Write(writable, 4, leaves - 1);
        }
        else
        {
            uint next = Read(trunkPage, 0);
            if (next != 0)
                CheckPage(transaction, next);
            taken = trunk;
            Write(await transaction.GetWritablePageAsync(1, cancellationToken).ConfigureAwait(false), FirstTrunkOffset, next);
        }
        Write(await transaction.GetWritablePageAsync(1, cancellationToken).ConfigureAwait(false), CountOffset, count - 1);
        (await transaction.GetWritablePageAsync(taken, cancellationToken).ConfigureAwait(false)).AsSpan().Clear();
        return taken;
    }

    public static async ValueTask FreeAsync(WriteTransaction transaction, uint page, CancellationToken cancellationToken)
    {
        CheckPage(transaction, page);
        byte[] one = await transaction.GetPageAsync(1, cancellationToken).ConfigureAwait(false);
        uint count = Read(one, CountOffset);
        // A freelist counted empty has no trunk, whatever number the header still holds.
        uint trunk = count == 0 ? 0 : Read(one, FirstTrunkOffset);
        if (count == uint.MaxValue || count >= transaction.PageCount)
            throw SqliteFormat.Malformed("the freelist counts more pages than the file holds");
        if (trunk != 0)
        {
            CheckPage(transaction, trunk);
            if (trunk == page)
                throw SqliteFormat.Malformed("a page is freed twice");
            byte[] trunkPage = await transaction.GetPageAsync(trunk, cancellationToken).ConfigureAwait(false);
            uint leaves = ReadLeafCount(transaction, trunkPage);
            if (leaves < transaction.UsableSize / 4 - 8)
            {
                byte[] writable = await transaction.GetWritablePageAsync(trunk, cancellationToken).ConfigureAwait(false);
                Write(writable, 8 + 4 * (int)leaves, page);
                Write(writable, 4, leaves + 1);
                Write(await transaction.GetWritablePageAsync(1, cancellationToken).ConfigureAwait(false), CountOffset, count + 1);
                return;
            }
        }
        else if (count != 0)
        {
            throw SqliteFormat.Malformed("the freelist counts pages but has no trunk");
        }
        byte[] newTrunk = await transaction.GetWritablePageAsync(page, cancellationToken).ConfigureAwait(false);
        newTrunk.AsSpan().Clear();
        Write(newTrunk, 0, trunk);
        byte[] header = await transaction.GetWritablePageAsync(1, cancellationToken).ConfigureAwait(false);
        Write(header, FirstTrunkOffset, page);
        Write(header, CountOffset, count + 1);
    }

    private static uint ReadLeafCount(WriteTransaction transaction, byte[] trunkPage)
    {
        uint leaves = Read(trunkPage, 4);
        if (leaves > transaction.UsableSize / 4 - 2)
            throw SqliteFormat.Malformed("a freelist trunk page holds too many leaves");
        return leaves;
    }

    private static void CheckPage(WriteTransaction transaction, uint page)
    {
        if (page < 2 || page > transaction.PageCount || page == transaction.LockBytePage)
            throw SqliteFormat.Malformed("the freelist names an invalid page");
    }

    private static uint Read(byte[] page, int offset) => BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(offset));

    private static void Write(byte[] page, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(page.AsSpan(offset), value);
}

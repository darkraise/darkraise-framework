// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/btree.c (btreeCreateTable, clearDatabasePage, btreeDropTable)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Freelist;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// Whole trees created and dropped: a new tree is one empty leaf; a dropped tree returns every page it reaches, its
// overflow chains included, to the freelist (btree.c clearDatabasePage). A drop walks at most 20 levels and
// reaches no page twice.
[Experimental("DRDATA001")]
internal static class TreePages
{
    public static async ValueTask<uint> CreateAsync(WriteTransaction transaction, byte type, CancellationToken cancellationToken)
    {
        uint root = await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false);
        byte[] data = await transaction.GetWritablePageAsync(root, cancellationToken).ConfigureAwait(false);
        PageEditor.Initialize(root, data, transaction.UsableSize, type);
        return root;
    }

    public static ValueTask DropAsync(WriteTransaction transaction, uint root, CancellationToken cancellationToken) =>
        FreeAsync(transaction, root, null, 0, [], cancellationToken);

    private static async ValueTask FreeAsync(
        WriteTransaction transaction,
        uint number,
        bool? table,
        int depth,
        HashSet<uint> visited,
        CancellationToken cancellationToken
    )
    {
        if (depth >= BTreeCursor.MaxDepth)
            throw SqliteFormat.Malformed("a B-tree is deeper than 20 levels");
        if (number < 2 || !visited.Add(number))
            throw SqliteFormat.Malformed("a B-tree reaches a page twice");
        byte[] data = await transaction.GetPageAsync(number, cancellationToken).ConfigureAwait(false);
        var page = BTreePage.Parse(number, data, transaction.UsableSize);
        if (table is { } isTable && page.IsTable != isTable)
            throw SqliteFormat.Malformed("a B-tree mixes table and index pages");
        for (int i = 0; i < page.CellCount; i++)
        {
            Cell cell = page.ReadCell(i);
            await Overflow.FreeAsync(transaction, cell, cancellationToken).ConfigureAwait(false);
            if (!page.IsLeaf)
                await FreeAsync(transaction, cell.LeftChild, page.IsTable, depth + 1, visited, cancellationToken)
                    .ConfigureAwait(false);
        }
        if (!page.IsLeaf)
            await FreeAsync(transaction, page.RightChild, page.IsTable, depth + 1, visited, cancellationToken)
                .ConfigureAwait(false);
        await FreePages.FreeAsync(transaction, number, cancellationToken).ConfigureAwait(false);
    }
}

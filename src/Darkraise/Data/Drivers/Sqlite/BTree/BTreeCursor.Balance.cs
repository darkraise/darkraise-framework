// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/btree.c (balance, balance_quick, balance_deeper, balance_nonroot)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Buffers.Binary;
using Darkraise.Data.Drivers.Sqlite.Freelist;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// Balancing after a change, as btree.c balances: from the changed page up, a page holding cells it could not place
// (overflow cells) or more than two thirds free is balanced with its siblings; a full root moves its content into a new
// child (balance_deeper); a table leaf that overflows past its last cell, as an append does, gets a new right sibling
// of that one cell (balance_quick); anything else redistributes the cells of up to three siblings and their dividers
// over as many pages as they need (balance_nonroot). Unlike btree.c, which moves cells between pages in place, the
// cells are copied first and every sibling is rebuilt from the copies, so no page is read after it was rewritten.
internal sealed partial class BTreeCursor
{
    // btree.c's NB: the most siblings balanced together, and up to two more pages for their cells.
    private const int Siblings = 3;

    private readonly List<(int Index, byte[] Cell)>?[] _overflow = new List<(int Index, byte[] Cell)>?[MaxDepth];

    private async ValueTask BalanceAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        int maxFree = _store.UsableSize * 2 / 3;
        while (true)
        {
            List<(int Index, byte[] Cell)>? overflow = _overflow[_depth];
            bool hasOverflow = overflow is { Count: > 0 };
            if (_depth == 0)
            {
                if (!hasOverflow)
                    return;
                await BalanceDeeperAsync(transaction, cancellationToken).ConfigureAwait(false);
                continue;
            }
            BTreePage page = _pages[_depth];
            if (!hasOverflow && new PageEditor(page).FreeSpace() <= maxFree)
                return;
            BTreePage parent = _pages[_depth - 1];
            if (
                page.Type == BTreePage.TableLeaf
                && overflow is [(int index, _)]
                && index == page.CellCount
                && parent.Number != 1
                && parent.CellCount == _indexes[_depth - 1]
            )
            {
                await BalanceQuickAsync(transaction, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await BalanceNonrootAsync(transaction, cancellationToken).ConfigureAwait(false);
            }
            _overflow[_depth] = null;
            _depth--;
        }
    }

    // The root's content, overflow cells included, moves to a new child; the root becomes an interior page of the same
    // kind whose only child is that page, and the cursor goes one level down into it.
    private async ValueTask BalanceDeeperAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        if (_depth + 1 >= MaxDepth)
            throw SqliteFormat.Malformed("a B-tree is deeper than 20 levels");
        uint childNumber = await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false);
        byte[] childData = await transaction.GetWritablePageAsync(childNumber, cancellationToken).ConfigureAwait(false);
        BTreePage root = await WritableAsync(transaction, _pages[0].Number, cancellationToken).ConfigureAwait(false);
        BTreePage child = PageEditor.CopyContent(root, childNumber, childData);
        PageEditor.Initialize(root.Number, root.Data, root.UsableSize, (byte)(root.Type & ~8));
        BinaryPrimitives.WriteUInt32BigEndian(root.Data.AsSpan(root.HeaderOffset + 8), childNumber);
        _pages[0] = BTreePage.Parse(root.Number, root.Data, root.UsableSize);
        _pages[1] = child;
        _indexes[1] = _indexes[0];
        _indexes[0] = 0;
        _overflow[1] = _overflow[0];
        _overflow[0] = null;
        _depth = 1;
    }

    // The one overflow cell goes alone onto a new leaf right of the page, and the parent gains a divider holding the
    // page's largest rowid.
    private async ValueTask BalanceQuickAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        BTreePage page = _pages[_depth];
        if (page.CellCount == 0)
            throw SqliteFormat.Malformed("a B-tree page holds no cell");
        byte[] cell = _overflow[_depth]![0].Cell;
        uint newNumber = await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false);
        byte[] newData = await transaction.GetWritablePageAsync(newNumber, cancellationToken).ConfigureAwait(false);
        PageEditor.Rebuild(newNumber, newData, page.UsableSize, BTreePage.TableLeaf, [cell], 0, 1, 0);
        byte[] divider = TableDivider(page.Number, page.ReadCell(page.CellCount - 1).Rowid);
        BTreePage parent = await WritableAsync(transaction, _pages[_depth - 1].Number, cancellationToken).ConfigureAwait(false);
        _pages[_depth - 1] = parent;
        InsertIntoParent(parent.CellCount, divider);
        BinaryPrimitives.WriteUInt32BigEndian(parent.Data.AsSpan(parent.HeaderOffset + 8), newNumber);
    }

    // Redistributes the cells of the cursor's page and up to two siblings, with the dividers between them, over as many
    // pages as they need, at most two more than before; the parent's dividers are replaced. When the parent is the root
    // and is left with no divider, the one page left moves into it and the tree loses a level (balance-shallower).
    private async ValueTask BalanceNonrootAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        int usable = _store.UsableSize;
        int parentDepth = _depth - 1;
        bool isRoot = parentDepth == 0;
        BTreePage parent = await WritableAsync(transaction, _pages[parentDepth].Number, cancellationToken).ConfigureAwait(false);
        _pages[parentDepth] = parent;
        int parentIndex = _indexes[parentDepth];

        // The parent may hold one overflow cell, the interior cell a delete put back in place of the one it removed;
        // it counts among the parent's cells at its index and is always one of the dividers balanced here.
        List<(int Index, byte[] Cell)>? parentOverflow = _overflow[parentDepth];
        if (parentOverflow is { Count: > 1 })
            throw new InvalidOperationException("A parent holds more than one overflow cell.");
        int overflowAt = parentOverflow is [(int at, _)] ? at : -1;
        int dividers = parent.CellCount + (overflowAt >= 0 ? 1 : 0);
        byte[] DividerAt(int index)
        {
            if (index == overflowAt)
                return parentOverflow![0].Cell;
            int real = overflowAt >= 0 && index > overflowAt ? index - 1 : index;
            return parent.Data.AsSpan(parent.CellOffset(real), parent.ReadCell(real).Size).ToArray();
        }

        // The siblings: the cursor's page and its neighbours, three when the parent has two dividers or more.
        int first;
        int oldCount;
        if (dividers < 2)
        {
            first = 0;
            oldCount = dividers + 1;
        }
        else
        {
            first =
                parentIndex == 0 ? 0
                : parentIndex == dividers ? dividers - 2
                : parentIndex - 1;
            oldCount = Siblings;
        }
        if (overflowAt >= 0 && (overflowAt < first || overflowAt > first + oldCount - 2))
            throw new InvalidOperationException("A parent's overflow cell is not among the dividers balanced.");
        var oldPages = new BTreePage[oldCount];
        var oldNumbers = new uint[oldCount];
        var dividerCells = new byte[oldCount - 1][];
        for (int i = 0; i < oldCount; i++)
        {
            if (i < oldCount - 1)
                dividerCells[i] = DividerAt(first + i);
            uint number =
                first + i == dividers
                    ? parent.RightChild
                    : BinaryPrimitives.ReadUInt32BigEndian(i < oldCount - 1 ? dividerCells[i] : DividerAt(first + i));
            if (number < 2 || Array.IndexOf(oldNumbers, number, 0, i) >= 0)
                throw SqliteFormat.Malformed("a B-tree reaches a page twice");
            oldNumbers[i] = number;
            oldPages[i] =
                first + i == parentIndex
                    ? _pages[_depth]
                    : await LoadAsync(_store, number, cancellationToken).ConfigureAwait(false);
        }
        var parentEditor = new PageEditor(parent);
        for (int i = 0; i < oldCount - 1 - (overflowAt >= 0 ? 1 : 0); i++)
            parentEditor.Drop(first);
        _overflow[parentDepth] = null;

        // Every cell in order, copied: a table's leaves hold no divider, every other level holds each divider between
        // its siblings' cells, a leaf divider without its child number, an interior one taking the left page's right
        // child as its own.
        byte type = oldPages[0].Type;
        bool leaf = oldPages[0].IsLeaf;
        bool leafData = type == BTreePage.TableLeaf;
        int leafCorrection = leaf ? 4 : 0;
        uint lastRightChild = oldPages[oldCount - 1].RightChild;
        var cells = new List<byte[]>();
        var cellCountOld = new int[oldCount];
        for (int i = 0; i < oldCount; i++)
        {
            BTreePage old = oldPages[i];
            if (old.Type != type)
                throw SqliteFormat.Malformed("a B-tree mixes page types on one level");
            List<(int Index, byte[] Cell)>? overflow = first + i == parentIndex ? _overflow[_depth] : null;
            int start = cells.Count;
            for (int c = 0; c < old.CellCount; c++)
                cells.Add(old.Data.AsSpan(old.CellOffset(c), old.ReadCell(c).Size).ToArray());
            if (overflow is not null)
            {
                foreach ((int index, byte[] cell) in overflow)
                {
                    if (index > cells.Count - start)
                        throw SqliteFormat.Malformed("an overflow cell is past its page");
                    cells.Insert(start + index, cell);
                }
            }
            cellCountOld[i] = cells.Count;
            if (i < oldCount - 1 && !leafData)
            {
                byte[] divider = dividerCells[i];
                if (leaf)
                {
                    cells.Add(divider[4..]);
                }
                else
                {
                    byte[] copy = (byte[])divider.Clone();
                    BinaryPrimitives.WriteUInt32BigEndian(copy, old.RightChild);
                    cells.Add(copy);
                }
            }
        }
        int total = cells.Count;
        int Size(int index) => 2 + PageEditor.Space(cells[index].Length);

        // How many pages the cells need and where each ends, packed to the left, then evened out from the right.
        int usableSpace = usable - 12 + leafCorrection;
        var sizeNew = new int[Siblings + 2];
        var countNew = new int[Siblings + 2];
        for (int i = 0; i < oldCount; i++)
        {
            int begin = i == 0 ? 0 : cellCountOld[i - 1] + (leafData ? 0 : 1);
            for (int c = begin; c < cellCountOld[i]; c++)
                sizeNew[i] += Size(c);
            countNew[i] = cellCountOld[i];
        }
        int pages = oldCount;
        for (int i = 0; i < pages; i++)
        {
            while (sizeNew[i] > usableSpace)
            {
                if (i + 1 >= pages)
                {
                    pages = i + 2;
                    if (pages > Siblings + 2)
                        throw SqliteFormat.Malformed("balanced cells need too many pages");
                    sizeNew[pages - 1] = 0;
                    countNew[pages - 1] = total;
                }
                int size = Size(countNew[i] - 1);
                sizeNew[i] -= size;
                if (!leafData)
                    size = countNew[i] < total ? Size(countNew[i]) : 0;
                sizeNew[i + 1] += size;
                countNew[i]--;
            }
            while (countNew[i] < total)
            {
                int size = Size(countNew[i]);
                if (sizeNew[i] + size > usableSpace)
                    break;
                sizeNew[i] += size;
                countNew[i]++;
                if (!leafData)
                    size = countNew[i] < total ? Size(countNew[i]) : 0;
                sizeNew[i + 1] -= size;
            }
            if (countNew[i] >= total)
                pages = i + 1;
            else if (countNew[i] <= (i > 0 ? countNew[i - 1] : 0))
                throw SqliteFormat.Malformed("balanced cells cannot be divided");
        }
        for (int i = pages - 1; i > 0; i--)
        {
            int sizeRight = sizeNew[i];
            int sizeLeft = sizeNew[i - 1];
            int right = countNew[i - 1] - 1;
            int down = right + 1 - (leafData ? 1 : 0);
            do
            {
                int sizeR = Size(right) - 2;
                int sizeD = Size(down) - 2;
                if (sizeRight != 0 && sizeRight + sizeD + 2 > sizeLeft - (sizeR + (i == pages - 1 ? 0 : 2)))
                    break;
                sizeRight += sizeD + 2;
                sizeLeft -= sizeR + 2;
                countNew[i - 1] = right;
                right--;
                down--;
            } while (right >= 0);
            sizeNew[i] = sizeRight;
            sizeNew[i - 1] = sizeLeft;
            if (countNew[i - 1] <= (i > 1 ? countNew[i - 2] : 0))
                throw SqliteFormat.Malformed("balanced cells cannot be divided");
        }

        // The pages: the old ones first, new ones from the freelist, numbered in ascending order left to right.
        var newNumbers = new uint[pages];
        for (int i = 0; i < pages; i++)
        {
            newNumbers[i] =
                i < oldCount
                    ? oldNumbers[i]
                    : await FreePages.AllocateAsync(transaction, cancellationToken).ConfigureAwait(false);
        }
        Array.Sort(newNumbers);

        // The parent: the last sibling's place points at the last new page, and a divider goes in after each new page
        // but the last.
        // The dividers are dropped already: the last sibling was the right child when no cell follows them.
        if (first == parent.CellCount)
            BinaryPrimitives.WriteUInt32BigEndian(parent.Data.AsSpan(parent.HeaderOffset + 8), newNumbers[pages - 1]);
        else
            BinaryPrimitives.WriteUInt32BigEndian(parent.Data.AsSpan(parent.CellOffset(first)), newNumbers[pages - 1]);
        var rightChildren = new uint[pages];
        rightChildren[pages - 1] = lastRightChild;
        for (int i = 0; i < pages - 1; i++)
        {
            int j = countNew[i];
            byte[] divider;
            if (!leaf)
            {
                rightChildren[i] = BinaryPrimitives.ReadUInt32BigEndian(cells[j]);
                divider = (byte[])cells[j].Clone();
                BinaryPrimitives.WriteUInt32BigEndian(divider, newNumbers[i]);
            }
            else if (leafData)
            {
                divider = TableDivider(newNumbers[i], LeafRowid(cells[j - 1]));
            }
            else
            {
                divider = new byte[4 + cells[j].Length];
                BinaryPrimitives.WriteUInt32BigEndian(divider, newNumbers[i]);
                cells[j].CopyTo(divider, 4);
            }
            InsertIntoParent(first + i, divider);
        }

        // The siblings, rebuilt from the copies.
        var newPages = new BTreePage[pages];
        for (int i = 0; i < pages; i++)
        {
            int begin = i == 0 ? 0 : countNew[i - 1] + (leafData ? 0 : 1);
            byte[] data = await transaction.GetWritablePageAsync(newNumbers[i], cancellationToken).ConfigureAwait(false);
            newPages[i] = PageEditor.Rebuild(
                newNumbers[i],
                data,
                usable,
                type,
                cells,
                begin,
                countNew[i] - begin,
                rightChildren[i]
            );
        }

        if (isRoot && parent.CellCount == 0 && _overflow[parentDepth] is null && pages == 1)
        {
            int free = new PageEditor(newPages[0]).FreeSpace();
            if (parent.HeaderOffset <= free)
            {
                _pages[parentDepth] = PageEditor.CopyContent(newPages[0], parent.Number, parent.Data);
                await FreePages.FreeAsync(transaction, newNumbers[0], cancellationToken).ConfigureAwait(false);
            }
        }
        for (int i = pages; i < oldCount; i++)
            await FreePages.FreeAsync(transaction, oldNumbers[i], cancellationToken).ConfigureAwait(false);
    }

    // Places a divider on the parent of the page being balanced, or keeps it as the parent's overflow cell once the
    // parent is full, so that the parent is balanced next (btree.c insertCell).
    private void InsertIntoParent(int index, byte[] divider)
    {
        int parentDepth = _depth - 1;
        List<(int Index, byte[] Cell)>? overflow = _overflow[parentDepth];
        if (overflow is null && new PageEditor(_pages[parentDepth]).TryInsert(index, divider))
            return;
        (_overflow[parentDepth] ??= []).Add((index, divider));
    }

    private async ValueTask<BTreePage> WritableAsync(
        WriteTransaction transaction,
        uint number,
        CancellationToken cancellationToken
    )
    {
        byte[] data = await transaction.GetWritablePageAsync(number, cancellationToken).ConfigureAwait(false);
        return BTreePage.Parse(number, data, _store.UsableSize);
    }

    private static byte[] TableDivider(uint child, long rowid)
    {
        byte[] divider = new byte[4 + Varint.Length(rowid)];
        BinaryPrimitives.WriteUInt32BigEndian(divider, child);
        Varint.Write(divider.AsSpan(4), rowid);
        return divider;
    }

    // A table leaf cell's rowid, after its payload size.
    private static long LeafRowid(byte[] cell)
    {
        int sizeLength = Varint.Read(cell, out _);
        if (sizeLength == 0 || Varint.Read(cell.AsSpan(sizeLength), out long rowid) == 0)
            throw SqliteFormat.Malformed("a cell overruns its page");
        return rowid;
    }
}

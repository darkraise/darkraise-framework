// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/btree.c (sqlite3BtreeInsert, sqlite3BtreeDelete)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// A position in one table or index tree. A table cursor rests on leaf cells; an index cursor also rests on interior
// cells, which are entries between their children. Each frame's index is the cell it rests on, or the child it went
// down through. Descent stops at 20 levels, and the pages entered since the last positioning or change of direction
// cannot outnumber the file's pages, so a malformed tree that reaches a page twice fails instead of running on. A
// position lasts until its tree is changed in any other way than through this cursor: btree.c saves every cursor's key
// and seeks it again (saveAllCursors), while here each use of the position is refused until the caller seeks again.
[Experimental("DRDATA001")]
internal sealed partial class BTreeCursor
{
    public const int MaxDepth = 20;

    private readonly IPageSource _store;
    private readonly BTreePage[] _pages = new BTreePage[MaxDepth];
    private readonly int[] _indexes = new int[MaxDepth];
    private int _depth = -1;
    private long _entered;
    private bool _forward = true;
    private TreeVersion _version;

    private BTreeCursor(IPageSource store, uint rootPage, bool isTable)
    {
        _store = store;
        RootPage = rootPage;
        IsTable = isTable;
    }

    public uint RootPage { get; }

    public bool IsTable { get; }

    public bool IsValid => _depth >= 0;

    public Cell CurrentCell
    {
        get
        {
            ThrowIfInvalid();
            return _pages[_depth].ReadCell(_indexes[_depth]);
        }
    }

    public long Rowid
    {
        get
        {
            if (!IsTable)
                throw new InvalidOperationException("An index cursor has no rowid.");
            return CurrentCell.Rowid;
        }
    }

    public static async ValueTask<BTreeCursor> OpenAsync(IPageSource store, uint rootPage, CancellationToken cancellationToken)
    {
        BTreePage root = await LoadAsync(store, rootPage, cancellationToken).ConfigureAwait(false);
        return new BTreeCursor(store, rootPage, root.IsTable);
    }

    public async ValueTask<bool> FirstAsync(CancellationToken cancellationToken)
    {
        await ResetAsync(forward: true, cancellationToken).ConfigureAwait(false);
        await DescendLeftmostAsync(cancellationToken).ConfigureAwait(false);
        return SettleOnLeaf(_pages[_depth].CellCount > 0 ? 0 : -1);
    }

    public async ValueTask<bool> LastAsync(CancellationToken cancellationToken)
    {
        await ResetAsync(forward: false, cancellationToken).ConfigureAwait(false);
        await DescendRightmostAsync(cancellationToken).ConfigureAwait(false);
        return SettleOnLeaf(_pages[_depth].CellCount - 1);
    }

    // A step inside a leaf completes at once; only a step that leaves its page awaits.
    public ValueTask<bool> NextAsync(CancellationToken cancellationToken)
    {
        if (!IsValid)
            return new(false);
        ThrowIfStale();
        Turn(forward: true);
        BTreePage page = _pages[_depth];
        if (!page.IsLeaf)
            return NextFromInteriorAsync(page, cancellationToken);
        if (++_indexes[_depth] < page.CellCount)
            return new(true);
        return NextFromParentAsync(cancellationToken);
    }

    private async ValueTask<bool> NextFromInteriorAsync(BTreePage page, CancellationToken cancellationToken)
    {
        _indexes[_depth]++;
        await PushAsync(page.Child(_indexes[_depth]), cancellationToken).ConfigureAwait(false);
        await DescendLeftmostAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async ValueTask<bool> NextFromParentAsync(CancellationToken cancellationToken)
    {
        while (--_depth >= 0)
        {
            BTreePage parent = _pages[_depth];
            int child = _indexes[_depth];
            if (child >= parent.CellCount)
                continue;
            if (!IsTable)
                return true;
            _indexes[_depth] = child + 1;
            await PushAsync(parent.Child(child + 1), cancellationToken).ConfigureAwait(false);
            await DescendLeftmostAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    public ValueTask<bool> PreviousAsync(CancellationToken cancellationToken)
    {
        if (!IsValid)
            return new(false);
        ThrowIfStale();
        Turn(forward: false);
        BTreePage page = _pages[_depth];
        if (!page.IsLeaf)
            return PreviousFromInteriorAsync(page, cancellationToken);
        if (--_indexes[_depth] >= 0)
            return new(true);
        return PreviousFromParentAsync(cancellationToken);
    }

    private async ValueTask<bool> PreviousFromInteriorAsync(BTreePage page, CancellationToken cancellationToken)
    {
        await PushAsync(page.Child(_indexes[_depth]), cancellationToken).ConfigureAwait(false);
        await DescendRightmostAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async ValueTask<bool> PreviousFromParentAsync(CancellationToken cancellationToken)
    {
        while (--_depth >= 0)
        {
            BTreePage parent = _pages[_depth];
            int child = _indexes[_depth];
            if (child == 0)
                continue;
            _indexes[_depth] = child - 1;
            if (!IsTable)
                return true;
            await PushAsync(parent.Child(child - 1), cancellationToken).ConfigureAwait(false);
            await DescendRightmostAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    // Rests on the row with this rowid and returns true, or on the next larger one (invalid when there is none).
    public async ValueTask<bool> SeekAsync(long rowid, CancellationToken cancellationToken)
    {
        if (!IsTable)
            throw new InvalidOperationException("A rowid seek needs a table cursor.");
        await DescendToRowidAsync(rowid, cancellationToken).ConfigureAwait(false);
        return await SettleAfterSeekAsync(_indexes[_depth], cancellationToken).ConfigureAwait(false) && Rowid == rowid;
    }

    // Inserts a table row, or replaces the row of the same rowid, through the write transaction the cursor reads;
    // the cursor rests on no entry afterwards. A failure inside leaves the transaction rollback-only (D13).
    public async ValueTask InsertAsync(long rowid, byte[] record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!IsTable)
            throw new InvalidOperationException("A rowid insert needs a table cursor.");
        WriteTransaction transaction = Writable();
        _depth = -1;
        await transaction
            .ChangeTreeAsync(RootPage, token => InsertRowAsync(transaction, rowid, record, token), cancellationToken)
            .ConfigureAwait(false);
    }

    // Inserts an index entry in the shape's order, or replaces an entry that compares equal on every column, wherever
    // it is, keeping an interior entry's child; the cursor rests on no entry afterwards.
    public async ValueTask InsertAsync(
        byte[] key,
        IndexShape shape,
        SqliteTextEncoding encoding,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(shape);
        if (IsTable)
            throw new InvalidOperationException("A key insert needs an index cursor.");
        RecordView parsed = RecordView.Parse(key, _store.Limits);
        WriteTransaction transaction = Writable();
        _depth = -1;
        await transaction
            .ChangeTreeAsync(
                RootPage,
                token => InsertEntryAsync(transaction, key, parsed, shape, encoding, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // Deletes the entry the cursor rests on and balances (btree.c sqlite3BtreeDelete): an interior entry is replaced by
    // the largest entry of its left subtree, moved up from its leaf. The cursor rests on no entry afterwards.
    public async ValueTask DeleteAsync(CancellationToken cancellationToken)
    {
        ThrowIfInvalid();
        WriteTransaction transaction = Writable();
        await transaction
            .ChangeTreeAsync(RootPage, token => DeleteCurrentAsync(transaction, token), cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask DeleteCurrentAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        try
        {
            int cellDepth = _depth;
            int cellIndex = _indexes[cellDepth];
            BTreePage page = _pages[cellDepth];
            Cell cell = page.ReadCell(cellIndex);
            bool interior = !page.IsLeaf;
            if (interior)
            {
                Turn(forward: false);
                await PreviousFromInteriorAsync(page, cancellationToken).ConfigureAwait(false);
            }
            await Overflow.FreeAsync(transaction, cell, cancellationToken).ConfigureAwait(false);
            int leafDepth = _depth;
            _depth = cellDepth;
            PageEditor editor = await EditAsync(transaction, cancellationToken).ConfigureAwait(false);
            editor.Drop(cellIndex);
            if (interior)
            {
                _depth = leafDepth;
                PageEditor leaf = await EditAsync(transaction, cancellationToken).ConfigureAwait(false);
                int last = leaf.Page.CellCount - 1;
                Cell moved = leaf.Page.ReadCell(last);
                byte[] replacement = new byte[4 + moved.Size];
                BinaryPrimitives.WriteUInt32BigEndian(replacement, _pages[cellDepth + 1].Number);
                leaf.Page.Data.AsSpan(leaf.Page.CellOffset(last), moved.Size).CopyTo(replacement.AsSpan(4));
                if (!editor.TryInsert(cellIndex, replacement))
                    _overflow[cellDepth] = [(cellIndex, replacement)];
                leaf.Drop(last);
            }
            await BalanceAsync(transaction, cancellationToken).ConfigureAwait(false);
            if (_depth > cellDepth)
            {
                _depth = cellDepth;
                await BalanceAsync(transaction, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _depth = -1;
            Array.Clear(_overflow);
        }
    }

    private async ValueTask InsertEntryAsync(
        WriteTransaction transaction,
        byte[] key,
        RecordView parsed,
        IndexShape shape,
        SqliteTextEncoding encoding,
        CancellationToken cancellationToken
    )
    {
        byte[] cell = await Cells.IndexLeafAsync(transaction, key, cancellationToken).ConfigureAwait(false);
        try
        {
            bool found = await DescendToKeyAsync(parsed, shape, encoding, cancellationToken).ConfigureAwait(false);
            int index = _indexes[_depth];
            BTreePage page = _pages[_depth];
            if (found)
            {
                Cell old = page.ReadCell(index);
                await Overflow.FreeAsync(transaction, old, cancellationToken).ConfigureAwait(false);
                if (!page.IsLeaf)
                {
                    byte[] interior = new byte[4 + cell.Length];
                    BinaryPrimitives.WriteUInt32BigEndian(interior, old.LeftChild);
                    cell.CopyTo(interior, 4);
                    cell = interior;
                }
                PageEditor editor = await EditAsync(transaction, cancellationToken).ConfigureAwait(false);
                editor.Drop(index);
            }
            await InsertCellAsync(transaction, index, cell, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _depth = -1;
            Array.Clear(_overflow);
        }
    }

    // Descends to the entry equal to the key on every column and returns true, or to the leaf where it would go.
    private async ValueTask<bool> DescendToKeyAsync(
        RecordView key,
        IndexShape shape,
        SqliteTextEncoding encoding,
        CancellationToken cancellationToken
    )
    {
        await ResetAsync(forward: true, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            BTreePage page = _pages[_depth];
            int low = 0;
            int high = page.CellCount;
            while (low < high)
            {
                int middle = (low + high) >>> 1;
                RecordView entry = await ReadRecordAsync(page, middle, cancellationToken).ConfigureAwait(false);
                if (RecordComparer.Compare(entry, key, shape, encoding) < 0)
                    low = middle + 1;
                else
                    high = middle;
            }
            _indexes[_depth] = low;
            if (low < page.CellCount)
            {
                RecordView entry = await ReadRecordAsync(page, low, cancellationToken).ConfigureAwait(false);
                if (entry.Count == key.Count && RecordComparer.Compare(entry, key, shape, encoding) == 0)
                    return true;
            }
            if (page.IsLeaf)
                return false;
            await PushAsync(page.Child(low), cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask InsertRowAsync(
        WriteTransaction transaction,
        long rowid,
        byte[] record,
        CancellationToken cancellationToken
    )
    {
        byte[] cell = await Cells.TableLeafAsync(transaction, rowid, record, cancellationToken).ConfigureAwait(false);
        try
        {
            await DescendToRowidAsync(rowid, cancellationToken).ConfigureAwait(false);
            int index = _indexes[_depth];
            BTreePage leaf = _pages[_depth];
            if (index < leaf.CellCount && leaf.ReadCell(index).Rowid == rowid)
            {
                await Overflow.FreeAsync(transaction, leaf.ReadCell(index), cancellationToken).ConfigureAwait(false);
                var editor = await EditAsync(transaction, cancellationToken).ConfigureAwait(false);
                editor.Drop(index);
            }
            await InsertCellAsync(transaction, index, cell, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _depth = -1;
            Array.Clear(_overflow);
        }
    }

    // Places the cell on the page the cursor rests on, at the index.
    private async ValueTask InsertCellAsync(
        WriteTransaction transaction,
        int index,
        byte[] cell,
        CancellationToken cancellationToken
    )
    {
        PageEditor editor = await EditAsync(transaction, cancellationToken).ConfigureAwait(false);
        if (editor.TryInsert(index, cell))
            return;
        _overflow[_depth] = [(index, cell)];
        await BalanceAsync(transaction, cancellationToken).ConfigureAwait(false);
    }

    // The page the cursor rests on made writable, in place of the copy it read.
    private async ValueTask<PageEditor> EditAsync(WriteTransaction transaction, CancellationToken cancellationToken)
    {
        uint number = _pages[_depth].Number;
        byte[] data = await transaction.GetWritablePageAsync(number, cancellationToken).ConfigureAwait(false);
        _pages[_depth] = BTreePage.Parse(number, data, _store.UsableSize);
        return new PageEditor(_pages[_depth]);
    }

    private WriteTransaction Writable() =>
        _store as WriteTransaction ?? throw new InvalidOperationException("The cursor does not read a write transaction.");

    // Descends to the leaf where the rowid is or would be; the leaf's index is the first cell not below it, which may be
    // past the last cell.
    private async ValueTask DescendToRowidAsync(long rowid, CancellationToken cancellationToken)
    {
        await ResetAsync(forward: true, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            BTreePage page = _pages[_depth];
            int low = 0;
            int high = page.CellCount;
            while (low < high)
            {
                int middle = (low + high) >>> 1;
                if (page.ReadCell(middle).Rowid < rowid)
                    low = middle + 1;
                else
                    high = middle;
            }
            _indexes[_depth] = low;
            if (page.IsLeaf)
                return;
            await PushAsync(page.Child(low), cancellationToken).ConfigureAwait(false);
        }
    }

    // Rests on the first entry not less than the key, comparing the columns the key holds, and returns whether that
    // entry's first columns equal it; invalid when every entry is less.
    public async ValueTask<bool> SeekAsync(
        RecordView key,
        IndexShape shape,
        SqliteTextEncoding encoding,
        CancellationToken cancellationToken
    )
    {
        if (IsTable)
            throw new InvalidOperationException("A key seek needs an index cursor.");
        await ResetAsync(forward: true, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            BTreePage page = _pages[_depth];
            int low = 0;
            int high = page.CellCount;
            while (low < high)
            {
                int middle = (low + high) >>> 1;
                RecordView entry = await ReadRecordAsync(page, middle, cancellationToken).ConfigureAwait(false);
                if (RecordComparer.Compare(entry, key, shape, encoding) < 0)
                    low = middle + 1;
                else
                    high = middle;
            }
            if (page.IsLeaf)
            {
                if (!await SettleAfterSeekAsync(low, cancellationToken).ConfigureAwait(false))
                    return false;
                RecordView found = await ReadRecordAsync(cancellationToken).ConfigureAwait(false);
                return RecordComparer.Compare(found, key, shape, encoding) == 0;
            }
            _indexes[_depth] = low;
            await PushAsync(page.Child(low), cancellationToken).ConfigureAwait(false);
        }
    }

    // The record of the entry the cursor rests on, its overflow read now.
    public ValueTask<RecordView> ReadRecordAsync(CancellationToken cancellationToken)
    {
        ThrowIfInvalid();
        if (IsTable && !_pages[_depth].IsLeaf)
            throw new InvalidOperationException("A table cursor rests only on leaf cells.");
        return ReadRecordAsync(_pages[_depth], _indexes[_depth], cancellationToken);
    }

    // A payload held on its page is parsed where it lies; only one with an overflow chain is copied out.
    private ValueTask<RecordView> ReadRecordAsync(BTreePage page, int index, CancellationToken cancellationToken)
    {
        try
        {
            Cell cell = page.ReadCell(index);
            if (cell.HasOverflow)
                return ReadOverflowRecordAsync(page, cell, cancellationToken);
            Payload.Check(_store, cell);
            return new(RecordView.Parse(page.Data, cell.PayloadOffset, cell.LocalSize, _store.Limits));
        }
        catch (DatabaseException e)
        {
            return ValueTask.FromException<RecordView>(e);
        }
    }

    private async ValueTask<RecordView> ReadOverflowRecordAsync(BTreePage page, Cell cell, CancellationToken cancellationToken)
    {
        byte[] payload = await Payload.ReadAsync(_store, page, cell, cancellationToken).ConfigureAwait(false);
        return RecordView.Parse(payload, _store.Limits);
    }

    private static async ValueTask<BTreePage> LoadAsync(IPageSource store, uint number, CancellationToken cancellationToken)
    {
        byte[] data = await store.GetPageAsync(number, cancellationToken).ConfigureAwait(false);
        return BTreePage.Parse(number, data, store.UsableSize);
    }

    private async ValueTask ResetAsync(bool forward, CancellationToken cancellationToken)
    {
        _depth = -1;
        _entered = 0;
        _forward = forward;
        _version = CurrentVersion;
        BTreePage root = await LoadAsync(_store, RootPage, cancellationToken).ConfigureAwait(false);
        if (root.IsTable != IsTable)
            throw SqliteFormat.Malformed("a B-tree mixes table and index pages");
        // Only page 1 may be an interior page without cells, briefly, as SQLite balances it.
        if (!root.IsLeaf && root.CellCount == 0 && RootPage != 1)
            throw SqliteFormat.Malformed("a B-tree page holds no cell");
        _depth = 0;
        _pages[0] = root;
        _indexes[0] = 0;
    }

    private async ValueTask PushAsync(uint number, CancellationToken cancellationToken)
    {
        if (_depth + 1 >= MaxDepth)
            throw SqliteFormat.Malformed("a B-tree is deeper than 20 levels");
        if (++_entered > _store.PageCount)
            throw SqliteFormat.Malformed("a B-tree reaches a page twice");
        BTreePage page = await LoadAsync(_store, number, cancellationToken).ConfigureAwait(false);
        if (page.IsTable != IsTable)
            throw SqliteFormat.Malformed("a B-tree mixes table and index pages");
        if (page.CellCount == 0)
            throw SqliteFormat.Malformed("a B-tree page holds no cell");
        _depth++;
        _pages[_depth] = page;
        _indexes[_depth] = 0;
    }

    private async ValueTask DescendLeftmostAsync(CancellationToken cancellationToken)
    {
        while (!_pages[_depth].IsLeaf)
        {
            _indexes[_depth] = 0;
            await PushAsync(_pages[_depth].Child(0), cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask DescendRightmostAsync(CancellationToken cancellationToken)
    {
        while (!_pages[_depth].IsLeaf)
        {
            int last = _pages[_depth].CellCount;
            _indexes[_depth] = last;
            await PushAsync(_pages[_depth].Child(last), cancellationToken).ConfigureAwait(false);
        }
        _indexes[_depth] = _pages[_depth].CellCount - 1;
    }

    // Only an empty root leaf leaves a first or last move with no cell.
    private bool SettleOnLeaf(int index)
    {
        if (index < 0)
        {
            _depth = -1;
            return false;
        }
        _indexes[_depth] = index;
        return true;
    }

    private async ValueTask<bool> SettleAfterSeekAsync(int index, CancellationToken cancellationToken)
    {
        int count = _pages[_depth].CellCount;
        if (count == 0)
            return SettleOnLeaf(-1);
        if (index < count)
            return SettleOnLeaf(index);
        _indexes[_depth] = count - 1;
        return await NextAsync(cancellationToken).ConfigureAwait(false);
    }

    private void Turn(bool forward)
    {
        if (_forward == forward)
            return;
        _forward = forward;
        _entered = 0;
    }

    private TreeVersion CurrentVersion => (_store as WriteTransaction)?.VersionOf(RootPage) ?? default;

    private void ThrowIfInvalid()
    {
        if (!IsValid)
            throw new InvalidOperationException("The cursor rests on no entry.");
        ThrowIfStale();
    }

    private void ThrowIfStale()
    {
        if (_version != CurrentVersion)
            throw new InvalidOperationException("The tree changed since the cursor was positioned; position it again.");
    }
}

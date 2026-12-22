// Origin: https://sqlite.org/src/tree?ci=version-3.55.0 src/btree.c (allocateSpace, pageFindSlot, defragmentPage, freeSpace, btreeComputeFreeSpace, rebuildPage, copyNodeContent)
// Version: SQLite 3.55.0, adapted for Darkraise.Data.
// Licence: public domain (THIRD-PARTY-NOTICES.md).
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// Changes to one writable B-tree page in place, as btree.c makes them: free space counted over the gap, the freeblocks
// and the fragmented bytes (btreeComputeFreeSpace); a cell placed in a freeblock that fits, else at the top of the gap,
// defragmenting when the gap is too small (allocateSpace, pageFindSlot, defragmentPage); a dropped cell's bytes joined
// to the freeblock list, merged with neighbours less than four bytes away (freeSpace). A cell takes at least four bytes.
// A freeblock list that is out of order, overlaps or leaves the page is malformed.
[Experimental("DRDATA001")]
internal sealed class PageEditor(BTreePage page)
{
    private readonly byte[] _data = page.Data;
    private readonly int _header = page.HeaderOffset;
    private readonly int _usable = page.UsableSize;

    public BTreePage Page { get; } = page;

    public static int Space(int cellSize) => Math.Max(cellSize, 4);

    // Sets up an empty page of the type, keeping page 1's database header.
    public static BTreePage Initialize(uint number, byte[] data, int usableSize, byte type)
    {
        int header = number == 1 ? Pager.DatabaseHeader.Size : 0;
        data[header] = type;
        data.AsSpan(header + 1, 4).Clear();
        Write16(data, header + 5, usableSize);
        data[header + 7] = 0;
        if (type is BTreePage.TableInterior or BTreePage.IndexInterior)
            data.AsSpan(header + 8, 4).Clear();
        return BTreePage.Parse(number, data, usableSize);
    }

    // Writes the cells as the page's whole content, packed at its end in order (btree.c rebuildPage), keeping page 1's
    // database header; an interior page gets the right child.
    public static BTreePage Rebuild(
        uint number,
        byte[] data,
        int usableSize,
        byte type,
        IReadOnlyList<byte[]> cells,
        int first,
        int count,
        uint rightChild
    )
    {
        BTreePage page = Initialize(number, data, usableSize, type);
        int header = page.HeaderOffset;
        if (!page.IsLeaf)
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(header + 8), rightChild);
        int pointer = page.CellPointerOffset;
        int pointerEnd = pointer + 2 * count;
        int top = usableSize;
        for (int i = first; i < first + count; i++)
        {
            byte[] cell = cells[i];
            int space = Space(cell.Length);
            top -= space;
            if (top < pointerEnd)
                throw SqliteFormat.Malformed("balanced cells do not fit their page");
            cell.CopyTo(data.AsSpan(top));
            data.AsSpan(top + cell.Length, space - cell.Length).Clear();
            Write16(data, pointer, top);
            pointer += 2;
        }
        Write16(data, header + 3, count);
        Write16(data, header + 5, top);
        data.AsSpan(pointer, top - pointer).Clear();
        return BTreePage.Parse(number, data, usableSize);
    }

    // Copies a page's header, cell pointers and content into another page, which may be page 1 or come from it: the
    // content keeps its offsets and the header moves to the target's place (btree.c copyNodeContent). The caller makes
    // sure the content starts past the target's header and pointers.
    public static BTreePage CopyContent(BTreePage from, uint toNumber, byte[] to)
    {
        int toHeader = toNumber == 1 ? Pager.DatabaseHeader.Size : 0;
        int content = from.CellContentStart;
        int headerLength = from.CellPointerEnd - from.HeaderOffset;
        if (toHeader + headerLength > content)
            throw SqliteFormat.Malformed("a B-tree page's content does not fit its new place");
        byte[] source = from.Data;
        source.AsSpan(content, from.UsableSize - content).CopyTo(to.AsSpan(content));
        source.AsSpan(from.HeaderOffset, headerLength).CopyTo(to.AsSpan(toHeader));
        to.AsSpan(toHeader + headerLength, content - toHeader - headerLength).Clear();
        return BTreePage.Parse(toNumber, to, from.UsableSize);
    }

    public int FreeSpace()
    {
        int top = Page.CellContentStart;
        int first = Page.CellPointerEnd;
        int free = Page.FragmentedBytes + top;
        int block = Page.FirstFreeblock;
        if (block != 0)
        {
            if (block < top)
                throw SqliteFormat.Malformed("a freeblock lies before the cell content area");
            while (true)
            {
                if (block > _usable - 4)
                    throw SqliteFormat.Malformed("a freeblock lies outside its page");
                int next = Read16(block);
                int size = Read16(block + 2);
                free += size;
                if (next <= block + size + 3)
                {
                    if (next != 0)
                        throw SqliteFormat.Malformed("freeblocks overlap or are out of order");
                    if (block + size > _usable)
                        throw SqliteFormat.Malformed("a freeblock runs past its page");
                    break;
                }
                block = next;
            }
        }
        if (free > _usable || free < first)
            throw SqliteFormat.Malformed("a B-tree page's free space is inconsistent");
        return free - first;
    }

    // Places the cell at the index and returns true, or returns false, changing nothing, when the page lacks room.
    public bool TryInsert(int index, ReadOnlySpan<byte> cell)
    {
        int space = Space(cell.Length);
        if (space + 2 > FreeSpace())
            return false;
        int offset = Allocate(space);
        cell.CopyTo(_data.AsSpan(offset));
        _data.AsSpan(offset + cell.Length, space - cell.Length).Clear();
        int pointers = Page.CellPointerOffset;
        int count = Page.CellCount;
        _data.AsSpan(pointers + 2 * index, 2 * (count - index)).CopyTo(_data.AsSpan(pointers + 2 * index + 2));
        Write16(_data, pointers + 2 * index, offset);
        Write16(_data, _header + 3, count + 1);
        return true;
    }

    public void Drop(int index)
    {
        int offset = Page.CellOffset(index);
        int size = Space(Page.ReadCell(index).Size);
        if (offset + size > _usable)
            throw SqliteFormat.Malformed("a cell runs past its page");
        Free(offset, size);
        int count = Page.CellCount - 1;
        if (count == 0)
        {
            _data.AsSpan(_header + 1, 4).Clear();
            Write16(_data, _header + 5, _usable);
            _data[_header + 7] = 0;
            return;
        }
        int pointers = Page.CellPointerOffset;
        _data.AsSpan(pointers + 2 * index + 2, 2 * (count - index)).CopyTo(_data.AsSpan(pointers + 2 * index));
        Write16(_data, _header + 3, count);
    }

    // Moves every cell to the end of the page in pointer order, leaving one gap and no freeblock or fragment. The gap is
    // then all the free space the page had, or its header, its freeblocks or its pointers were false.
    public void Defragment()
    {
        int free = FreeSpace();
        byte[] copy = (byte[])_data.Clone();
        var source = BTreePage.Parse(Page.Number, copy, _usable);
        int first = Page.CellPointerEnd;
        int top = _usable;
        for (int i = 0; i < source.CellCount; i++)
        {
            int offset = source.CellOffset(i);
            int size = Space(source.ReadCell(i).Size);
            top -= size;
            if (top < first || offset + size > _usable)
                throw SqliteFormat.Malformed("a B-tree page's cells overlap");
            copy.AsSpan(offset, size).CopyTo(_data.AsSpan(top));
            Write16(_data, Page.CellPointerOffset + 2 * i, top);
        }
        if (top - first != free)
            throw SqliteFormat.Malformed("a B-tree page's free space is inconsistent");
        _data[_header + 1] = 0;
        _data[_header + 2] = 0;
        _data[_header + 7] = 0;
        Write16(_data, _header + 5, top);
        _data.AsSpan(first, top - first).Clear();
    }

    private int Allocate(int size)
    {
        int gap = Page.CellPointerEnd;
        int top = Page.CellContentStart;
        if (gap > top)
            throw SqliteFormat.Malformed("a B-tree page's cell pointers overrun its content");
        if (Page.FirstFreeblock != 0 && gap + 2 <= top)
        {
            int slot = FindSlot(size);
            if (slot != 0)
            {
                if (slot <= gap)
                    throw SqliteFormat.Malformed("a freeblock lies before the cell content area");
                return slot;
            }
        }
        if (gap + 2 + size > top)
        {
            Defragment();
            top = Page.CellContentStart;
        }
        top -= size;
        Write16(_data, _header + 5, top);
        return top;
    }

    // The first freeblock that holds the size: taken whole, the rest counted as fragments, when less than four bytes
    // would be left (refused once the page holds more than 57 fragmented bytes, so the caller defragments), else its end
    // is cut off.
    private int FindSlot(int size)
    {
        int previous = _header + 1;
        int block = Read16(previous);
        int last = _usable - size;
        while (block <= last)
        {
            int blockSize = Read16(block + 2);
            int left = blockSize - size;
            if (left >= 0)
            {
                if (left < 4)
                {
                    if (_data[_header + 7] > 57)
                        return 0;
                    _data.AsSpan(block, 2).CopyTo(_data.AsSpan(previous));
                    _data[_header + 7] += (byte)left;
                    return block;
                }
                if (block + left > last)
                    throw SqliteFormat.Malformed("a freeblock runs past its page");
                Write16(_data, block + 2, left);
                return block + left;
            }
            previous = block;
            block = Read16(block);
            if (block <= previous)
            {
                if (block != 0)
                    throw SqliteFormat.Malformed("freeblocks overlap or are out of order");
                return 0;
            }
        }
        if (block > last + size - 4)
            throw SqliteFormat.Malformed("a freeblock lies outside its page");
        return 0;
    }

    private void Free(int start, int size)
    {
        int end = start + size;
        int previous = _header + 1;
        int fragments = 0;
        int next;
        if (Read16(previous) == 0)
        {
            next = 0;
        }
        else
        {
            while ((next = Read16(previous)) < start)
            {
                if (next <= previous)
                {
                    if (next == 0)
                        break;
                    throw SqliteFormat.Malformed("freeblocks overlap or are out of order");
                }
                previous = next;
            }
            if (next > _usable - 4)
                throw SqliteFormat.Malformed("a freeblock lies outside its page");
            if (next != 0 && end + 3 >= next)
            {
                if (end > next)
                    throw SqliteFormat.Malformed("a freed cell overlaps a freeblock");
                fragments = next - end;
                end = next + Read16(next + 2);
                if (end > _usable)
                    throw SqliteFormat.Malformed("a freeblock runs past its page");
                size = end - start;
                next = Read16(next);
            }
            if (previous > _header + 1)
            {
                int previousEnd = previous + Read16(previous + 2);
                if (previousEnd + 3 >= start)
                {
                    if (previousEnd > start)
                        throw SqliteFormat.Malformed("a freed cell overlaps a freeblock");
                    fragments += start - previousEnd;
                    size = end - previous;
                    start = previous;
                }
            }
            if (fragments > _data[_header + 7])
                throw SqliteFormat.Malformed("a B-tree page's fragment count is inconsistent");
            _data[_header + 7] -= (byte)fragments;
        }
        int top = Page.CellContentStart;
        if (start <= top)
        {
            if (start < top || previous != _header + 1)
                throw SqliteFormat.Malformed("a freed cell lies before the cell content area");
            Write16(_data, _header + 1, next);
            Write16(_data, _header + 5, end);
        }
        else
        {
            Write16(_data, previous, start);
            Write16(_data, start, next);
            Write16(_data, start + 2, size);
        }
    }

    private int Read16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset));

    private static void Write16(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), (ushort)value);
}

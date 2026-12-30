using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// One B-tree page (fileformat2 §1.6): its header and cell pointer array checked against the usable size when parsed,
// each cell checked when it is read.
[Experimental("DRDATA001")]
internal readonly struct BTreePage
{
    public const byte IndexInterior = 2;
    public const byte TableInterior = 5;
    public const byte IndexLeaf = 10;
    public const byte TableLeaf = 13;

    private BTreePage(uint number, byte[] data, int headerOffset, int usableSize)
    {
        Number = number;
        Data = data;
        HeaderOffset = headerOffset;
        UsableSize = usableSize;
    }

    public uint Number { get; }

    public byte[] Data { get; }

    public int HeaderOffset { get; }

    public int UsableSize { get; }

    public byte Type => Data[HeaderOffset];

    public bool IsLeaf => Type is TableLeaf or IndexLeaf;

    public bool IsTable => Type is TableLeaf or TableInterior;

    public int FirstFreeblock => BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(HeaderOffset + 1));

    public int CellCount => BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(HeaderOffset + 3));

    // Zero stands for 65,536.
    public int CellContentStart
    {
        get
        {
            int value = BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(HeaderOffset + 5));
            return value == 0 ? 65536 : value;
        }
    }

    public int FragmentedBytes => Data[HeaderOffset + 7];

    public uint RightChild => IsLeaf ? 0 : BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(HeaderOffset + 8));

    public int CellPointerOffset => HeaderOffset + (IsLeaf ? 8 : 12);

    public int CellPointerEnd => CellPointerOffset + 2 * CellCount;

    public static BTreePage Parse(uint number, byte[] data, int usableSize)
    {
        var page = new BTreePage(number, data, number == 1 ? DatabaseHeader.Size : 0, usableSize);
        if (page.Type is not (IndexInterior or TableInterior or IndexLeaf or TableLeaf))
            throw SqliteFormat.Malformed("a B-tree page has an invalid type");
        if (page.CellPointerEnd > usableSize)
            throw SqliteFormat.Malformed("a B-tree page's cell pointers overrun the page");
        return page;
    }

    // The child a descent takes: cell index's left child, or the right child past the last cell.
    public uint Child(int index) =>
        index < CellCount ? BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(CellOffset(index))) : RightChild;

    public int CellOffset(int index)
    {
        int offset = BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(CellPointerOffset + 2 * index));
        if (offset < CellPointerEnd || offset > UsableSize - 4)
            throw SqliteFormat.Malformed("a cell pointer is outside its page");
        return offset;
    }

    public Cell ReadCell(int index)
    {
        int offset = CellOffset(index);
        ReadOnlySpan<byte> span = Data.AsSpan(offset, UsableSize - offset);
        int position = 0;
        uint leftChild = 0;
        if (!IsLeaf)
        {
            leftChild = BinaryPrimitives.ReadUInt32BigEndian(span);
            position = 4;
        }
        if (Type == TableInterior)
        {
            int keyLength = Varint.Read(span[position..], out long key);
            if (keyLength == 0)
                throw SqliteFormat.Malformed("a cell overruns its page");
            return new Cell(leftChild, key, 0, offset, 0, 0, position + keyLength);
        }
        int sizeLength = Varint.Read(span[position..], out long payloadSize);
        if (sizeLength == 0 || payloadSize < 0)
            throw SqliteFormat.Malformed("a cell overruns its page");
        position += sizeLength;
        long rowid = 0;
        if (Type == TableLeaf)
        {
            int rowidLength = Varint.Read(span[position..], out rowid);
            if (rowidLength == 0)
                throw SqliteFormat.Malformed("a cell overruns its page");
            position += rowidLength;
        }
        int local = LocalPayload(payloadSize, IsTable, UsableSize);
        uint overflow = 0;
        int end = position + local;
        if (local < payloadSize)
        {
            if (end + 4 > span.Length)
                throw SqliteFormat.Malformed("a cell overruns its page");
            overflow = BinaryPrimitives.ReadUInt32BigEndian(span[end..]);
            end += 4;
        }
        else if (end > span.Length)
        {
            throw SqliteFormat.Malformed("a cell overruns its page");
        }
        return new Cell(leftChild, rowid, payloadSize, offset + position, local, overflow, end);
    }

    // How much of a payload stays on the page (fileformat2 §1.6); the rest goes to overflow pages of usable - 4 bytes.
    public static int LocalPayload(long payloadSize, bool table, int usableSize)
    {
        long maxLocal = table ? usableSize - 35 : (usableSize - 12) * 64 / 255 - 23;
        if (payloadSize <= maxLocal)
            return (int)payloadSize;
        long minLocal = (usableSize - 12) * 32 / 255 - 23;
        long k = minLocal + (payloadSize - minLocal) % (usableSize - 4);
        return (int)(k <= maxLocal ? k : minLocal);
    }
}

// One cell: Rowid is a table leaf's rowid or a table interior's key; PayloadOffset is where the local payload starts on
// the page; Size counts the cell's bytes on the page, the overflow page number included.
[Experimental("DRDATA001")]
internal readonly record struct Cell(
    uint LeftChild,
    long Rowid,
    long PayloadSize,
    int PayloadOffset,
    int LocalSize,
    uint OverflowPage,
    int Size
)
{
    public bool HasOverflow => LocalSize < PayloadSize;
}

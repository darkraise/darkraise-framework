using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Shaping.OpenType;

// Big-endian reads at absolute offsets of one table; a read past its end is a damaged table, never an
// IndexOutOfRangeException (shaping plan D11).
internal readonly struct TableReader(ReadOnlyMemory<byte> data, string tag)
{
    public ReadOnlyMemory<byte> Data => data;

    public string Tag => tag;

    public int Length => data.Length;

    public byte UInt8(int offset)
    {
        Require(offset, 1);
        return data.Span[offset];
    }

    public ushort UInt16(int offset)
    {
        Require(offset, 2);
        return BinaryPrimitives.ReadUInt16BigEndian(data.Span.Slice(offset, 2));
    }

    public short Int16(int offset)
    {
        Require(offset, 2);
        return BinaryPrimitives.ReadInt16BigEndian(data.Span.Slice(offset, 2));
    }

    public uint UInt32(int offset)
    {
        Require(offset, 4);
        return BinaryPrimitives.ReadUInt32BigEndian(data.Span.Slice(offset, 4));
    }

    // An array of count items of size bytes each at offset.
    public void Require(int offset, long count, int size)
    {
        if (offset < 0 || count < 0 || offset + (count * size) > data.Length)
        {
            throw Damaged($"an array of {count} entries at {offset} passes its end");
        }
    }

    public void Require(int offset, int size)
    {
        if (offset < 0 || offset > data.Length - size)
        {
            throw Damaged($"a read of {size} bytes at {offset} passes its end");
        }
    }

    public MalformedFileException Damaged(string reason) => new($"The {tag.TrimEnd()} table is damaged: {reason}.");
}

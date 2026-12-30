using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Archives.Reading;

/// <summary>Reads the numbers of a header that is in memory.</summary>
internal ref struct HeaderReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    internal int Position { get; private set; }

    internal readonly int Left => _data.Length - Position;

    internal ReadOnlySpan<byte> Take(long count)
    {
        if (count < 0 || count > Left)
            throw new MalformedFileException("A header of the archive ends too early.");
        ReadOnlySpan<byte> taken = _data.Slice(Position, (int)count);
        Position += (int)count;
        return taken;
    }

    internal byte Byte() => Take(1)[0];

    internal ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    internal uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    internal ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    /// <summary>A number as 7z writes it: the ones at the start of the first byte tell how many bytes follow.</summary>
    internal ulong SevenZipNumber()
    {
        int first = Byte(),
            mask = 0x80;
        ulong value = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((first & mask) == 0)
                return value | ((ulong)(first & (mask - 1)) << (8 * i));
            value |= (ulong)Byte() << (8 * i);
            mask >>= 1;
        }

        return value;
    }

    /// <summary>A number as RAR 5 writes it: seven bits in a byte, the lowest first.</summary>
    internal ulong RarNumber()
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte part = Byte();
            value |= (ulong)(part & 0x7F) << shift;
            if ((part & 0x80) == 0)
                return value;
        }

        throw new MalformedFileException("A number in a header of the archive is too long.");
    }
}

// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_bit_stream.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jbig2;

// Bits, first bit highest, of one segment's data. Reading past the end is malformed.
internal ref struct Jbig2BitReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    // In bits.
    private long _position;

    // At most 32 bits.
    public uint ReadBits(int count)
    {
        uint value = Peek(count);
        Skip(count);
        return value;
    }

    // The next bits, at most 32, zeros past the end.
    public readonly uint Peek(int count)
    {
        int at = (int)(_position >> 3);
        ulong word = 0;
        if (at <= _data.Length - 8)
        {
            word = BinaryPrimitives.ReadUInt64BigEndian(_data[at..]);
        }
        else
        {
            for (int i = 0; at + i < _data.Length; i++)
            {
                word |= (ulong)_data[at + i] << (56 - (8 * i));
            }
        }

        return (uint)((word << (int)(_position & 7)) >> 32 >> (32 - count));
    }

    public void Skip(int count)
    {
        if (count > (_data.Length * 8L) - _position)
        {
            throw Ended();
        }

        _position += count;
    }

    // Drops the bits left in the last byte read.
    public void Align() => _position = (_position + 7) & ~7L;

    // Passes over count whole bytes and gives the place of the first. The reader stands at a byte boundary.
    public int TakeBytes(long count)
    {
        int start = (int)(_position >> 3);
        if (count < 0 || count > _data.Length - start)
        {
            throw Ended();
        }

        _position += count * 8;
        return start;
    }

    private static MalformedFileException Ended() => new("A JBIG2 segment's Huffman data ends early.");
}

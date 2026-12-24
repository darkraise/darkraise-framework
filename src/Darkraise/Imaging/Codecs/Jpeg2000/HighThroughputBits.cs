// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/ht_dec.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The bit streams of a high throughput block, written without their stuffed bits, first bit lowest, into a buffer that
// a bit position then reads. OpenJPEG removes the stuffing four bytes at a time while it decodes; the bits are the same,
// also those of damaged data, where a bit that should have been stuffed is or-ed into the bit after it.
internal static class HighThroughputBits
{
    // The bytes a buffer needs past its last readable bit: Peek loads eight at a time, and the streams are written so.
    internal const int Padding = 16;

    internal static int BufferLength(int bits) => ((bits + 7) >> 3) + Padding;

    // At least 57 bits from position, which is at most the bits the buffer was made for.
    internal static ulong Peek(ReadOnlySpan<byte> bits, int position) =>
        BinaryPrimitives.ReadUInt64LittleEndian(bits[(position >> 3)..]) >> (position & 7);

    // A stream that grows forward: the byte after a 0xff holds seven bits. Past its end every bit is that of fill, 0 or
    // 0xff.
    internal static void CopyForward(ReadOnlySpan<byte> source, byte fill, Span<byte> target)
    {
        const ulong Ones = 0x0101010101010101;
        const ulong Tops = 0x8080808080808080;
        ulong pending = 0;
        int count = 0;
        int read = 0;
        int written = 0;
        bool stuffed = false;
        while (read < source.Length && written + sizeof(ulong) <= target.Length)
        {
            if (!stuffed && read + sizeof(ulong) <= source.Length)
            {
                ulong word = BinaryPrimitives.ReadUInt64LittleEndian(source[read..]);
                if (((~word - Ones) & word & Tops) == 0)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(target[written..], pending | (word << count));
                    pending = word >> 1 >> (63 - count);
                    read += sizeof(ulong);
                    written += sizeof(ulong);
                    continue;
                }
            }
            uint value = source[read++];
            pending |= (ulong)value << count;
            count += stuffed ? 7 : 8;
            stuffed = value == 0xff;
            if (count >= 8)
            {
                target[written++] = (byte)pending;
                pending >>= 8;
                count -= 8;
            }
        }
        Finish(pending | (fill == 0 ? 0 : ulong.MaxValue << count), fill, target[written..]);
    }

    // A stream that grows backward from the end of source: a byte whose low seven bits are ones holds only these when
    // the byte before it in the stream, at the index above, is over 0x8f; stuffed says so of the first byte. The stream
    // starts with the count bits of pending. Past its end every bit is 0.
    internal static void CopyBackward(ReadOnlySpan<byte> source, ulong pending, int count, bool stuffed, Span<byte> target)
    {
        const ulong Ones = 0x0101010101010101;
        const ulong Tops = 0x8080808080808080;
        int read = source.Length;
        int written = 0;
        while (read > 0 && written + sizeof(ulong) <= target.Length)
        {
            if (read >= sizeof(ulong))
            {
                ulong word = BinaryPrimitives.ReadUInt64BigEndian(source[(read - sizeof(ulong))..]);
                if ((((word & ~Tops) + Ones) & Tops) == 0)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(target[written..], pending | (word << count));
                    pending = word >> 1 >> (63 - count);
                    stuffed = word >> 56 > 0x8f;
                    read -= sizeof(ulong);
                    written += sizeof(ulong);
                    continue;
                }
            }
            uint value = source[--read];
            pending |= (ulong)value << count;
            count += stuffed && (value & 0x7f) == 0x7f ? 7 : 8;
            stuffed = value > 0x8f;
            if (count >= 8)
            {
                target[written++] = (byte)pending;
                pending >>= 8;
                count -= 8;
            }
        }
        Finish(pending, 0, target[written..]);
    }

    // The bits held back, then the fill.
    private static void Finish(ulong pending, byte fill, Span<byte> rest)
    {
        if (rest.Length < sizeof(ulong))
            return;
        BinaryPrimitives.WriteUInt64LittleEndian(rest, pending);
        rest[sizeof(ulong)..].Fill(fill);
    }
}

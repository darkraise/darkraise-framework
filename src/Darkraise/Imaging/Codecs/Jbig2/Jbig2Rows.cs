using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The packed rows of a page, 1 black, as rows of a byte a pixel, 0 black.
internal static class Jbig2Rows
{
    // The eight pixels of each packed byte, the first in the highest one.
    private static readonly ulong[] Pixels = CreatePixels();

    // Writes gray.Length pixels of a packed row from column x on. The row holds them all.
    public static void Expand(ReadOnlySpan<byte> row, int x, Span<byte> gray)
    {
        row = row[(x >> 3)..];
        int shift = x & 7;
        ulong[] pixels = Pixels;
        int i = 0;
        for (; gray.Length >= 8; i++, gray = gray[8..])
        {
            BinaryPrimitives.WriteUInt64BigEndian(gray, pixels[Byte(row, i, shift)]);
        }

        if (!gray.IsEmpty)
        {
            Span<byte> last = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(last, pixels[Byte(row, i, shift)]);
            last[..gray.Length].CopyTo(gray);
        }
    }

    private static byte Byte(ReadOnlySpan<byte> row, int index, int shift)
    {
        int bits = row[index] << shift;
        return (byte)(shift == 0 || index + 1 == row.Length ? bits : bits | (row[index + 1] >> (8 - shift)));
    }

    private static ulong[] CreatePixels()
    {
        var pixels = new ulong[256];
        for (int packed = 0; packed < pixels.Length; packed++)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                if ((packed >> bit & 1) == 0)
                {
                    pixels[packed] |= 0xFFUL << (bit * 8);
                }
            }
        }

        return pixels;
    }
}

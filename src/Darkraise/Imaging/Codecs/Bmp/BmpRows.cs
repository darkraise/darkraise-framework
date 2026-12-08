using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Bmp;

// Uncompressed BMP rows to straight Bgra8.
internal static class BmpRows
{
    // row holds the bytes of header.Width pixels (its padding may be missing) and bgra four bytes per pixel.
    internal static void DecodeRow(ReadOnlySpan<byte> row, Span<byte> bgra, in BmpHeader header)
    {
        int width = header.Width;
        switch (header.BitCount)
        {
            case 24:
                for (int x = 0; x < width; x++)
                {
                    bgra[x * 4] = row[x * 3];
                    bgra[(x * 4) + 1] = row[(x * 3) + 1];
                    bgra[(x * 4) + 2] = row[(x * 3) + 2];
                    bgra[(x * 4) + 3] = 255;
                }
                break;
            case 16:
                for (int x = 0; x < width; x++)
                    WriteMasked(BinaryPrimitives.ReadUInt16LittleEndian(row[(x * 2)..]), bgra[(x * 4)..], header.Masks);
                break;
            case 32:
                for (int x = 0; x < width; x++)
                    WriteMasked(BinaryPrimitives.ReadUInt32LittleEndian(row[(x * 4)..]), bgra[(x * 4)..], header.Masks);
                break;
            default:
                int bitCount = header.BitCount;
                int perByte = 8 / bitCount;
                int indexMask = (1 << bitCount) - 1;
                uint[] palette = header.Palette;
                for (int x = 0; x < width; x++)
                {
                    int shift = 8 - (bitCount * ((x % perByte) + 1));
                    int index = (row[x / perByte] >> shift) & indexMask;
                    BinaryPrimitives.WriteUInt32LittleEndian(bgra[(x * 4)..], palette[index]);
                }
                break;
        }
    }

    private static void WriteMasked(uint value, Span<byte> bgra, in Masks masks)
    {
        bgra[3] = masks.Alpha.IsEmpty ? (byte)255 : masks.Alpha.Extract(value);
        bgra[2] = masks.Red.Extract(value);
        bgra[1] = masks.Green.Extract(value);
        bgra[0] = masks.Blue.Extract(value);
    }
}

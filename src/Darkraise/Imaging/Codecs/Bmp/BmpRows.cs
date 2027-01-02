using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;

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
                // The order of the colours is the same on both sides.
                PixelConverter.ConvertRows(PixelFormat.Rgb8, row, width * 3, PixelFormat.Rgba8, bgra, width * 4, width, 1);
                break;
            case 16:
                for (int x = 0; x < width; x++)
                    WriteMasked(BinaryPrimitives.ReadUInt16LittleEndian(row[(x * 2)..]), bgra[(x * 4)..], header.Masks);
                break;
            case 32 when header.Masks.AreBgra:
                uint opaque = header.Masks.Alpha.IsEmpty ? 0xFF000000 : 0;
                for (int x = 0; x < width; x++)
                {
                    uint value = BinaryPrimitives.ReadUInt32LittleEndian(row.Slice(x * 4, 4));
                    BinaryPrimitives.WriteUInt32LittleEndian(bgra.Slice(x * 4, 4), value | opaque);
                }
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

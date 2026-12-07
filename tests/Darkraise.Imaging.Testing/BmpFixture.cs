using System.Buffers.Binary;

namespace Darkraise.Imaging.Testing;

// Builds .bmp files field by field for the managed reader's tests: any header size, bit count and
// compression, with the palette and colour masks placed where each header version keeps them.
public static class BmpFixture
{
    // A 12-byte header is the OS/2 core header (16-bit size fields, no compression field). A header under 40
    // bytes holds only the fields that fit in it whole. Masks follow a 40-byte header as extra bytes (three for
    // compression 3, four for compression 6: as many as are given); a larger header holds as many of them as fit
    // from header offset 40.
    public static byte[] Build(
        int headerSize,
        int width,
        int height,
        int bitCount,
        int compression,
        byte[] pixels,
        byte[]? palette = null,
        uint[]? masks = null,
        int colorsUsed = 0
    )
    {
        int masksAfter = headerSize == 40 && masks is not null ? masks.Length * 4 : 0;
        int pixelOffset = 14 + headerSize + masksAfter + (palette?.Length ?? 0);
        var file = new byte[pixelOffset + pixels.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), pixelOffset);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), headerSize);
        if (headerSize == 12)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(20), (ushort)height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(22), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), (ushort)bitCount);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(26), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(28), (ushort)bitCount);
            if (headerSize >= 20)
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(30), compression);
            if (headerSize >= 24)
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), pixels.Length);
            if (headerSize >= 36)
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(46), colorsUsed);
            if (masks is not null)
            {
                int fit = headerSize == 40 ? masks.Length : Math.Min(masks.Length, (headerSize - 40) / 4);
                for (int i = 0; i < fit; i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(54 + (i * 4)), masks[i]);
            }
        }
        palette?.CopyTo(file, 14 + headerSize + masksAfter);
        pixels.CopyTo(file, pixelOffset);
        return file;
    }

    // valueAt(x, y) is the raw pixel value for image row y, 0 at the top: a palette index, a 16-bit or 32-bit
    // word, or B | G << 8 | R << 16 for 24 bits. Rows are padded to four bytes and stored bottom-up unless
    // topDown.
    public static byte[] Rows(int width, int height, int bitCount, Func<int, int, uint> valueAt, bool topDown = false)
    {
        int stride = ((width * bitCount) + 31) / 32 * 4;
        var data = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            var row = data.AsSpan((topDown ? y : height - 1 - y) * stride, stride);
            for (int x = 0; x < width; x++)
            {
                uint value = valueAt(x, y);
                switch (bitCount)
                {
                    case 1:
                    case 2:
                    case 4:
                    case 8:
                        int bit = x * bitCount;
                        row[bit / 8] |= (byte)(value << (8 - bitCount - (bit % 8)));
                        break;
                    case 16:
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(x * 2)..], (ushort)value);
                        break;
                    case 24:
                        row[x * 3] = (byte)value;
                        row[(x * 3) + 1] = (byte)(value >> 8);
                        row[(x * 3) + 2] = (byte)(value >> 16);
                        break;
                    default:
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(x * 4)..], value);
                        break;
                }
            }
        }
        return data;
    }

    // Entries are B, G, R, and for entrySize 4 a reserved byte that a reader must ignore.
    public static byte[] Palette(int entries, int entrySize)
    {
        var palette = new byte[entries * entrySize];
        for (int i = 0; i < entries; i++)
        {
            palette[i * entrySize] = (byte)((i * 29) + 3);
            palette[(i * entrySize) + 1] = (byte)((i * 53) + 7);
            palette[(i * entrySize) + 2] = (byte)((i * 97) + 1);
            if (entrySize == 4)
                palette[(i * entrySize) + 3] = 0x5A;
        }
        return palette;
    }
}

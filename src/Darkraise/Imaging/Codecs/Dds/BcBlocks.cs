using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Dds;

// BC1 to BC5 blocks, each into a 4x4 run of pixels at a byte pitch. The arithmetic follows Pillow's BcnDecode.c, the
// conformance reference: 5- and 6-bit endpoints widen by bit replication and interpolants divide with truncation, which
// the D3D specification's tolerance allows.
internal static class BcBlocks
{
    // BC1 colour with its punch-through alpha, or (alwaysFourColours) BC2 and BC3's colour half, which ignores the
    // endpoint order. RGBA, 4 bytes a pixel.
    public static void DecodeColour(ReadOnlySpan<byte> block, Span<byte> target, int pitch, bool alwaysFourColours)
    {
        ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block);
        ushort c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        uint indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        Span<byte> palette = stackalloc byte[16];
        Widen565(c0, palette);
        Widen565(c1, palette[4..]);
        if (c0 > c1 || alwaysFourColours)
        {
            for (int c = 0; c < 3; c++)
            {
                palette[8 + c] = (byte)(((2 * palette[c]) + palette[4 + c]) / 3);
                palette[12 + c] = (byte)((palette[c] + (2 * palette[4 + c])) / 3);
            }
            palette[11] = 255;
            palette[15] = 255;
        }
        else
        {
            for (int c = 0; c < 3; c++)
            {
                palette[8 + c] = (byte)((palette[c] + palette[4 + c]) / 2);
                palette[12 + c] = 0;
            }
            palette[11] = 255;
            palette[15] = 0;
        }
        for (int y = 0; y < 4; y++)
        {
            Span<byte> row = target.Slice(y * pitch, 16);
            for (int x = 0; x < 4; x++)
            {
                int index = (int)(indices >> (2 * ((4 * y) + x))) & 3;
                palette.Slice(index * 4, 4).CopyTo(row.Slice(x * 4, 4));
            }
        }
    }

    // BC2's explicit 4-bit alpha into byte 3 of each RGBA pixel.
    public static void DecodeExplicitAlpha(ReadOnlySpan<byte> block, Span<byte> target, int pitch)
    {
        ulong bits = BinaryPrimitives.ReadUInt64LittleEndian(block);
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int a = (int)(bits >> (4 * ((4 * y) + x))) & 0xF;
                target[(y * pitch) + (x * 4) + 3] = (byte)(a * 17);
            }
        }
    }

    // A BC3 alpha block, or a BC4 or BC5 channel, into byte `channel` of each pixel of `pixelBytes` bytes. A signed
    // block's endpoints are shifted by 128 into 0-255 before interpolating, as Pillow does.
    public static void DecodeInterpolated(
        ReadOnlySpan<byte> block,
        Span<byte> target,
        int pitch,
        int pixelBytes,
        int channel,
        bool signed
    )
    {
        int a0 = signed ? (sbyte)block[0] + 128 : block[0];
        int a1 = signed ? (sbyte)block[1] + 128 : block[1];
        Span<byte> values = stackalloc byte[8];
        values[0] = (byte)a0;
        values[1] = (byte)a1;
        if (a0 > a1)
        {
            for (int i = 1; i < 7; i++)
                values[i + 1] = (byte)((((7 - i) * a0) + (i * a1)) / 7);
        }
        else
        {
            for (int i = 1; i < 5; i++)
                values[i + 1] = (byte)((((5 - i) * a0) + (i * a1)) / 5);
            values[6] = 0;
            values[7] = 255;
        }
        ulong indices = 0;
        for (int i = 0; i < 6; i++)
            indices |= (ulong)block[2 + i] << (8 * i);
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int index = (int)(indices >> (3 * ((4 * y) + x))) & 7;
                target[(y * pitch) + (x * pixelBytes) + channel] = values[index];
            }
        }
    }

    private static void Widen565(ushort colour, Span<byte> rgba)
    {
        int r = (colour >> 11) & 0x1F;
        int g = (colour >> 5) & 0x3F;
        int b = colour & 0x1F;
        rgba[0] = (byte)((r << 3) | (r >> 2));
        rgba[1] = (byte)((g << 2) | (g >> 4));
        rgba[2] = (byte)((b << 3) | (b >> 2));
        rgba[3] = 255;
    }
}

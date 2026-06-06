using System;
using System.Buffers.Binary;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Aft;

public static class AftBitmapConverter
{
    public static RawBitmap RenderGlyph(AftFont font, int recordIndex, uint color)
    {
        if (recordIndex < 0 || recordIndex >= font.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(recordIndex));
        }
        AftRecord rec = font.Records[recordIndex];

        int width = rec.LeftSpace + rec.CharWidth + rec.RightSpace;
        int height = font.Header.Height + font.Header.VertSpace * 2 + 2;
        if (width <= 0 || height <= 0)
        {
            return new RawBitmap(
                Math.Max(1, width),
                Math.Max(1, height),
                PixelFormat.Bgra32,
                new byte[Math.Max(1, width) * Math.Max(1, height) * 4]
            );
        }
        byte[] pixels = new byte[width * height * 4];

        int yBase = font.Header.Height + font.Header.VertSpace + 1;
        DecodeLayer(rec.Layer0, typ: 0, color, pixels, width, height, rec.Layer0.X, yBase + rec.Layer0.Y);
        DecodeLayer(rec.Layer1, typ: 1, color, pixels, width, height, rec.Layer1.X, yBase + rec.Layer1.Y);

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    public static RawBitmap RenderStrip(AftFont font, uint color)
    {
        if (font.Records.Count == 0)
        {
            int h = font.Header.Height + font.Header.VertSpace * 2 + 2;
            return new RawBitmap(1, Math.Max(1, h), PixelFormat.Bgra32, new byte[Math.Max(1, h) * 4]);
        }

        int height = font.Header.Height + font.Header.VertSpace * 2 + 2;
        int totalWidth = 0;
        foreach (AftRecord r in font.Records)
        {
            int gw = r.LeftSpace + r.CharWidth + r.RightSpace;
            if (gw > 0)
            {
                totalWidth += gw;
            }
        }
        if (totalWidth == 0)
        {
            totalWidth = 1;
        }
        byte[] strip = new byte[totalWidth * height * 4];

        int xOffset = 0;
        for (int i = 0; i < font.Records.Count; i++)
        {
            RawBitmap glyph = RenderGlyph(font, i, color);
            CopyBitmap(glyph, strip, totalWidth, xOffset, 0);
            xOffset += glyph.Width;
        }
        return new RawBitmap(totalWidth, height, PixelFormat.Bgra32, strip);
    }

    private static void CopyBitmap(RawBitmap src, byte[] dst, int dstWidth, int dstX, int dstY)
    {
        int strideSrc = src.Width * 4;
        int strideDst = dstWidth * 4;
        for (int y = 0; y < src.Height; y++)
        {
            int srcRow = y * strideSrc;
            int dstRow = (dstY + y) * strideDst + dstX * 4;
            Buffer.BlockCopy(src.Pixels, srcRow, dst, dstRow, strideSrc);
        }
    }

    private static void DecodeLayer(
        AftLayer layer,
        int typ,
        uint color,
        byte[] destination,
        int dstWidth,
        int dstHeight,
        int placeX,
        int placeY
    )
    {
        if (layer.Size == 0 || layer.Data.Length < 16)
        {
            return;
        }

        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(layer.Data.AsSpan(0, 4));
        int w = (int)BinaryPrimitives.ReadUInt32LittleEndian(layer.Data.AsSpan(4, 4));
        int h = (int)BinaryPrimitives.ReadUInt32LittleEndian(layer.Data.AsSpan(8, 4));
        if (w <= 0 || h <= 0)
        {
            return;
        }

        byte[] glyph = new byte[w * h * 4];

        int dat = 0;
        int msz = 0;
        int cnt = 0;
        ReadOnlySpan<byte> payload = layer.Data.AsSpan(16);
        int sizeOut = w * h * 4;

        byte br = (byte)((color >> 16) & 0xFF);
        byte bg = (byte)((color >> 8) & 0xFF);
        byte bb = (byte)(color & 0xFF);

        while (cnt < count && dat < payload.Length && msz < sizeOut)
        {
            byte c = payload[dat++];
            if (c == 0)
            {
                cnt++;
                continue;
            }
            if (c == 0x80)
            {
                msz += w * 4;
                cnt++;
                continue;
            }
            if ((c & 0x80) != 0)
            {
                int n = c & 0x7F;
                for (int i = 0; i < n && cnt < count && dat <= payload.Length && msz < sizeOut; i++)
                {
                    int py = msz / 4 / w;
                    int px = msz / 4 - py * w;
                    int p = (h - py - 1) * w * 4;
                    if (typ == 1)
                    {
                        if (dat >= payload.Length)
                        {
                            return;
                        }
                        byte alpha = payload[dat++];
                        glyph[p + px * 4 + 0] = bb;
                        glyph[p + px * 4 + 1] = bg;
                        glyph[p + px * 4 + 2] = br;
                        glyph[p + px * 4 + 3] = alpha;
                        cnt++;
                    }
                    else
                    {
                        glyph[p + px * 4 + 0] = bb;
                        glyph[p + px * 4 + 1] = bg;
                        glyph[p + px * 4 + 2] = br;
                        glyph[p + px * 4 + 3] = 0xFF;
                    }
                    msz += 4;
                }
            }
            else
            {
                msz += c * 4;
                cnt++;
            }
        }

        for (int y = 0; y < h; y++)
        {
            int dy = placeY + y;
            if (dy < 0 || dy >= dstHeight)
            {
                continue;
            }
            int srcRow = y * w * 4;
            int dstRow = dy * dstWidth * 4 + placeX * 4;
            for (int x = 0; x < w; x++)
            {
                int dx = placeX + x;
                if (dx < 0 || dx >= dstWidth)
                {
                    continue;
                }
                int sOff = srcRow + x * 4;
                int dOff = dstRow + x * 4;
                if (glyph[sOff] != 0 || glyph[sOff + 1] != 0 || glyph[sOff + 2] != 0 || glyph[sOff + 3] != 0)
                {
                    destination[dOff] = glyph[sOff];
                    destination[dOff + 1] = glyph[sOff + 1];
                    destination[dOff + 2] = glyph[sOff + 2];
                    destination[dOff + 3] = glyph[sOff + 3];
                }
            }
        }
    }
}

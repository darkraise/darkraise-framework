using System;
using System.Buffers.Binary;
using System.IO;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// Encodes a Bgra32 source row buffer into the RLE byte stream used by GIType 1, 2, and 3
/// layer payloads. Inverse of GiEncodedStreamDecoder.WalkStream — same control-byte vocabulary
/// (0x00/0x80 end of row, 0x01..0x7F skip-run, 0x81..0xFF write-run).
/// </summary>
internal static class GiEncodedStreamEncoder
{
    internal const int LayerHeaderSize = 16;
    private const int MaxRunLength = 0x7F;

    /// <summary>Layer 0 of Type 1 and Type 2 — only fully-opaque pixels written.</summary>
    public static byte[] EncodeOpaqueRgb565Layer(byte[] bgra32Pixels, int width, int height) =>
        BuildLayer(bgra32Pixels, width, height, bitsPerPixel: 2, qualifies: IsFullyOpaque, writePixel: WriteOpaqueRgb565);

    /// <summary>Layer 1 of Type 2 — only partial-alpha pixels written, premultiplied RGB565.</summary>
    public static byte[] EncodeTransAlphaRgb565Layer(byte[] bgra32Pixels, int width, int height) =>
        BuildLayer(bgra32Pixels, width, height, bitsPerPixel: 2, qualifies: IsPartialAlpha, writePixel: WritePremultipliedRgb565);

    /// <summary>Layer 2 of Type 2 — alpha-shadow byte (63 - alpha/4) per partial-alpha pixel.</summary>
    public static byte[] EncodeAlphaShadowLayer(byte[] bgra32Pixels, int width, int height) =>
        BuildLayer(bgra32Pixels, width, height, bitsPerPixel: 1, qualifies: IsPartialAlpha, writePixel: WriteAlphaShadow);

    /// <summary>Phase 7d-2 entry point retained for source compatibility.</summary>
    public static byte[] EncodeRgb565Layer(byte[] bgra32Pixels, int width, int height) =>
        EncodeOpaqueRgb565Layer(bgra32Pixels, width, height);

    // ---- internals ----

    private delegate bool PixelQualifies(byte b, byte g, byte r, byte a);
    private delegate void WritePixelData(byte b, byte g, byte r, byte a, Stream sink);

    private static byte[] BuildLayer(
        byte[] bgra32Pixels,
        int width,
        int height,
        int bitsPerPixel,
        PixelQualifies qualifies,
        WritePixelData writePixel
    )
    {
        if (bgra32Pixels.Length < width * height * 4)
        {
            throw new ArgumentException($"Expected at least {width * height * 4} bytes; got {bgra32Pixels.Length}.");
        }

        using var bodyStream = new MemoryStream();
        WriteBody(bodyStream, bgra32Pixels, width, height, qualifies, writePixel);
        byte[] body = bodyStream.ToArray();

        byte[] result = new byte[LayerHeaderSize + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0, 4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8, 4), (uint)height);
        // Bytes 12..15 stay zero (decoder ignores them).
        body.CopyTo(result, LayerHeaderSize);
        return result;
    }

    private static void WriteBody(
        Stream body,
        byte[] bgra32Pixels,
        int width,
        int height,
        PixelQualifies qualifies,
        WritePixelData writePixel
    )
    {
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * width;
            int end = width;
            while (end > 0 && !PixelQualifiesAt(bgra32Pixels, rowStart + end - 1, qualifies))
                end--;

            int x = 0;
            while (x < end)
            {
                bool writes = PixelQualifiesAt(bgra32Pixels, rowStart + x, qualifies);
                int run = 0;
                while (
                    x + run < end && run < MaxRunLength && PixelQualifiesAt(bgra32Pixels, rowStart + x + run, qualifies) == writes
                )
                    run++;
                if (writes)
                {
                    body.WriteByte((byte)(0x80 | run));
                    for (int n = 0; n < run; n++)
                    {
                        int off = (rowStart + x + n) * 4;
                        writePixel(bgra32Pixels[off], bgra32Pixels[off + 1], bgra32Pixels[off + 2], bgra32Pixels[off + 3], body);
                    }
                }
                else
                {
                    body.WriteByte((byte)run);
                }
                x += run;
            }

            // The decoder moves to the next row only on 0x00/0x80, so every row ends with one, empty or not.
            body.WriteByte(0x80);
        }
    }

    private static bool PixelQualifiesAt(byte[] pixels, int pixelIndex, PixelQualifies qualifies)
    {
        int off = pixelIndex * 4;
        return qualifies(pixels[off + 0], pixels[off + 1], pixels[off + 2], pixels[off + 3]);
    }

    // ---- predicates ----

    private static bool IsFullyOpaque(byte b, byte g, byte r, byte a) => a == 0xFF;

    private static bool IsPartialAlpha(byte b, byte g, byte r, byte a) => a > 0 && a < 0xFF;

    // ---- pixel encoders ----

    private static void WriteOpaqueRgb565(byte b, byte g, byte r, byte a, Stream sink)
    {
        int r5 = (r * 31 + 127) / 255;
        int g6 = (g * 63 + 127) / 255;
        int b5 = (b * 31 + 127) / 255;
        ushort packed = (ushort)((r5 << 11) | (g6 << 5) | b5);
        sink.WriteByte((byte)(packed & 0xFF));
        sink.WriteByte((byte)((packed >> 8) & 0xFF));
    }

    private static void WritePremultipliedRgb565(byte b, byte g, byte r, byte a, Stream sink)
    {
        // Pre-multiply BGR by alpha/255 before quantizing to 565.
        int bm = (b * a + 127) / 255;
        int gm = (g * a + 127) / 255;
        int rm = (r * a + 127) / 255;
        int r5 = (rm * 31 + 127) / 255;
        int g6 = (gm * 63 + 127) / 255;
        int b5 = (bm * 31 + 127) / 255;
        ushort packed = (ushort)((r5 << 11) | (g6 << 5) | b5);
        sink.WriteByte((byte)(packed & 0xFF));
        sink.WriteByte((byte)((packed >> 8) & 0xFF));
    }

    private static void WriteAlphaShadow(byte b, byte g, byte r, byte a, Stream sink)
    {
        // alpha = (63 - input) * 4 in the decoder, so input = 63 - (alpha / 4) clamped to 0..63.
        int shadow = 63 - (a / 4);
        if (shadow < 0)
        {
            shadow = 0;
        }
        if (shadow > 63)
        {
            shadow = 63;
        }
        sink.WriteByte((byte)shadow);
    }
}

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

    /// <summary>
    /// The stored color is premultiplied, and the decoder divides it back out with its own rounding, so a
    /// naive premultiply-and-quantize does not invert it: a pixel read from a file came back up to 11 levels
    /// off when saved. Each channel instead takes the stored value the decoder turns into the nearest color,
    /// which for a pixel that was itself decoded is the one it came from.
    /// </summary>
    private static void WritePremultipliedRgb565(byte b, byte g, byte r, byte a, Stream sink)
    {
        int level = 63 - Shadow(a);
        int r5 = NearestStored.Five[level][r];
        int g6 = NearestStored.Six[level][g];
        int b5 = NearestStored.Five[level][b];
        ushort packed = (ushort)((r5 << 11) | (g6 << 5) | b5);
        sink.WriteByte((byte)(packed & 0xFF));
        sink.WriteByte((byte)((packed >> 8) & 0xFF));
    }

    private static void WriteAlphaShadow(byte b, byte g, byte r, byte a, Stream sink) => sink.WriteByte((byte)Shadow(a));

    // alpha = (63 - input) * 4 in the decoder, so input = 63 - (alpha / 4) clamped to 0..63.
    private static int Shadow(byte a) => Math.Clamp(63 - (a / 4), 0, 63);

    /// <summary>For each stored alpha level (alpha = level * 4) and each 8-bit target, the 5- or 6-bit value the
    /// decoder turns into the color closest to that target. Built once, from the decoder's own arithmetic.</summary>
    private static class NearestStored
    {
        public static readonly byte[][] Five = Build(31);
        public static readonly byte[][] Six = Build(63);

        private static byte[][] Build(int max)
        {
            var table = new byte[64][];
            var decoded = new int[max + 1];
            for (int level = 0; level < 64; level++)
            {
                int alpha = level << 2;
                for (int value = 0; value <= max; value++)
                {
                    byte expanded = GiEncodedStreamDecoder.Expand(value, max);
                    // A clear pixel keeps its color as stored; the decoder divides only a partial alpha out.
                    decoded[value] = alpha == 0 ? expanded : GiEncodedStreamDecoder.UnPremultiplyChannel(expanded, alpha);
                }
                var row = new byte[256];
                for (int target = 0; target < 256; target++)
                {
                    int best = 0;
                    for (int value = 1; value <= max; value++)
                    {
                        if (Math.Abs(decoded[value] - target) < Math.Abs(decoded[best] - target))
                            best = value;
                    }
                    row[target] = (byte)best;
                }
                table[level] = row;
            }
            return table;
        }
    }
}

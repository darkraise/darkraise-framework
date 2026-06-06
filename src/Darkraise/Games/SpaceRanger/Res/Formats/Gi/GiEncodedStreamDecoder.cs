using System;
using System.Buffers.Binary;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// Decodes the run-length-style encoded layer payload used by GIType 1, 2, and 3.
/// Port of the commented-out DecodeGI block in modGI_Decode.bas, generalized via per-pixel
/// callbacks so the same walker handles plain RGB565, alpha-shadow, and trans-alpha layers.
/// </summary>
public static class GiEncodedStreamDecoder
{
    internal const int LayerHeaderSize = 16;

    /// <summary>
    /// Decode a bits=2 RGB565 layer onto a BGRA32 destination. Transparent pixels in the stream
    /// leave the destination unchanged. Opaque pixels write B, G, R from the RGB565 component
    /// scaling formula and A = 255.
    /// </summary>
    public static unsafe void DecodeLayer565(ReadOnlySpan<byte> stream, int dstWidth, int dstHeight, Span<byte> destination)
    {
        WalkStream(stream, dstWidth, dstHeight, bits: 2, &Write565Pixel, destination);
    }

    /// <summary>
    /// Decode a bits=2 trans-alpha (pre-multiplied) color layer. Functionally identical to
    /// DecodeLayer565 in this implementation: the source pixels were stored as already-alpha-
    /// multiplied 565 values, so we paint them as opaque BGRA. The companion alpha-shadow
    /// layer (decoded earlier) supplies the actual alpha gradient. Named separately so
    /// future refinement can diverge if visual cross-check reveals OKGR-specific blending.
    /// </summary>
    public static unsafe void DecodeTransAlphaLayer(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        Span<byte> destination
    )
    {
        DecodeLayer565(stream, dstWidth, dstHeight, destination);
    }

    private static unsafe void WalkStream(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        int bits,
        delegate* <ReadOnlySpan<byte>, Span<byte>, void> writePixel,
        Span<byte> destination
    )
    {
        if (stream.Length < LayerHeaderSize)
        {
            return;
        }

        uint dataSize = BinaryPrimitives.ReadUInt32LittleEndian(stream[..4]);
        int layerWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(4, 4));
        int layerHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(8, 4));

        if (layerWidth <= 0 || layerHeight <= 0)
        {
            return;
        }

        int dat = 0;
        long sz = 0;
        long msz = 0;
        long totalPixels = (long)layerWidth * layerHeight;
        long expectedDestPixels = (long)dstWidth * dstHeight;

        ReadOnlySpan<byte> payload = stream[LayerHeaderSize..];

        while (sz < dataSize && dat < payload.Length && msz < totalPixels && msz < expectedDestPixels)
        {
            byte c = payload[dat];
            dat++;
            sz++;

            if (c == 0)
            {
                continue;
            }
            if (c == 0x80)
            {
                msz += layerWidth;
                continue;
            }
            if ((c & 0x80) != 0)
            {
                int count = c & 0x7F;
                for (int n = 0; n < count; n++)
                {
                    if (sz >= dataSize || dat + bits > payload.Length || msz >= totalPixels || msz >= expectedDestPixels)
                    {
                        return;
                    }

                    int x = (int)(msz % layerWidth);
                    int y = (int)(msz / layerWidth);
                    if (x < dstWidth && y < dstHeight)
                    {
                        int dstOffset = (y * dstWidth + x) * 4;
                        writePixel(payload.Slice(dat, bits), destination.Slice(dstOffset, 4));
                    }

                    msz++;
                    dat += bits;
                    sz += bits;
                }
            }
            else
            {
                msz += c;
            }
        }
    }

    /// <summary>
    /// Decode a bits=1 alpha-shadow layer onto a BGRA32 destination. Each opaque byte is an
    /// alpha index in 0..63; the destination pixel's alpha becomes (63 - input) * 4 and its
    /// existing BGR channels are unshaded via UnShadeChannel.
    /// </summary>
    public static unsafe void DecodeAlphaLayer(ReadOnlySpan<byte> stream, int dstWidth, int dstHeight, Span<byte> destination)
    {
        WalkStream(stream, dstWidth, dstHeight, bits: 1, &WriteAlphaPixel, destination);
    }

    private static void WriteAlphaPixel(ReadOnlySpan<byte> input, Span<byte> destination)
    {
        int alpha = (63 - input[0]) * 4;
        if (alpha < 0)
        {
            alpha = 0;
        }
        if (alpha > 255)
        {
            alpha = 255;
        }
        destination[0] = UnShadeChannel(destination[0], alpha);
        destination[1] = UnShadeChannel(destination[1], alpha);
        destination[2] = UnShadeChannel(destination[2], alpha);
        destination[3] = (byte)alpha;
    }

    private static byte UnShadeChannel(byte source, int alpha)
    {
        if (alpha == 0)
        {
            return 0;
        }
        if (source == 0)
        {
            return 0;
        }
        if (alpha >= 255)
        {
            return 255;
        }
        double n = (source * 255.0 + 1.0) / alpha;
        int rounded = (int)System.Math.Round(n, System.MidpointRounding.ToEven);
        if (rounded > 255)
        {
            rounded = 255;
        }
        if (rounded < 0)
        {
            rounded = 0;
        }
        return (byte)rounded;
    }

    private static void Write565Pixel(ReadOnlySpan<byte> input, Span<byte> destination)
    {
        ushort packed = (ushort)(input[0] | (input[1] << 8));
        int r5 = (packed >> 11) & 0x1F;
        int g6 = (packed >> 5) & 0x3F;
        int b5 = packed & 0x1F;
        destination[0] = (byte)((b5 * 255 + 1) / 31);
        destination[1] = (byte)((g6 * 255 + 1) / 63);
        destination[2] = (byte)((r5 * 255 + 1) / 31);
        destination[3] = 0xFF;
    }
}

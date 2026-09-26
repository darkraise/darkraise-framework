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
    /// Decode an INDEXED encoded layer (GIType 3). The stream carries one palette-index byte per pixel
    /// instead of the pixel itself, and the palette sits between the header and the opcodes.
    /// <para>
    /// Layout, from the disabled <c>DecodeGI</c> reference in ResEditor's <c>modGI_Decode.bas</c>: the
    /// header byte at offset 12 is the palette's ENTRY COUNT, where 0 means 256; the palette follows the
    /// 16-byte header and occupies <c>count * <paramref name="paletteEntryBytes"/></c> bytes; the opcode
    /// stream starts after it. (Verified against real files: for a layer declaring dataSize 924 with a
    /// 256-entry 2-byte palette, 16 + 512 + 924 is exactly the payload length.)
    /// </para>
    /// <para>
    /// A 2-byte entry is RGB565 alone, so the layer is opaque. A 4-byte entry is RGB565 plus a 6-bit
    /// alpha at offset +2 — that layer both sets alpha and un-premultiplies the color it writes, the
    /// same relationship the separate shadow layer has in GIType 2.
    /// </para>
    /// </summary>
    public static void DecodeIndexedLayer(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        int originX,
        int originY,
        int paletteEntryBytes,
        Span<byte> destination
    )
    {
        if (stream.Length < LayerHeaderSize || (paletteEntryBytes != 2 && paletteEntryBytes != 4))
        {
            return;
        }

        int layerWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(4, 4));
        int layerHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(8, 4));
        if (layerWidth <= 0 || layerHeight <= 0)
        {
            return;
        }

        int paletteCount = stream[12];
        if (paletteCount == 0)
        {
            paletteCount = 256;
        }

        int paletteBytes = paletteCount * paletteEntryBytes;
        if (LayerHeaderSize + paletteBytes > stream.Length)
        {
            return;
        }

        ReadOnlySpan<byte> palette = stream.Slice(LayerHeaderSize, paletteBytes);
        ReadOnlySpan<byte> payload = stream[(LayerHeaderSize + paletteBytes)..];

        int dat = 0;
        int x = 0,
            y = 0;

        while (dat < payload.Length && y < layerHeight)
        {
            byte c = payload[dat];
            dat++;

            if (c == 0 || c == 0x80)
            {
                x = 0;
                y++;
                continue;
            }

            if ((c & 0x80) != 0)
            {
                int count = c & 0x7F;
                for (int n = 0; n < count; n++)
                {
                    if (dat >= payload.Length)
                    {
                        return;
                    }

                    int entry = payload[dat] * paletteEntryBytes;
                    int destX = originX + x;
                    int destY = originY + y;
                    if (
                        entry + paletteEntryBytes <= palette.Length
                        && destX >= 0
                        && destY >= 0
                        && destX < dstWidth
                        && destY < dstHeight
                    )
                    {
                        Span<byte> pixel = destination.Slice((destY * dstWidth + destX) * 4, 4);
                        Write565Pixel(palette.Slice(entry, 2), pixel);
                        if (paletteEntryBytes == 4)
                        {
                            ApplyAlphaSample(palette[entry + 2], pixel);
                        }
                    }

                    x++;
                    dat++;
                }
            }
            else
            {
                x += c;
            }
        }
    }

    /// <summary>
    /// Decode a bits=2 RGB565 layer onto a BGRA32 destination. Transparent pixels in the stream
    /// leave the destination unchanged. Opaque pixels write B, G, R from the RGB565 component
    /// scaling formula and A = 255.
    /// </summary>
    public static unsafe void DecodeLayer565(ReadOnlySpan<byte> stream, int dstWidth, int dstHeight, Span<byte> destination) =>
        DecodeLayer565(stream, dstWidth, dstHeight, originX: 0, originY: 0, destination);

    /// <inheritdoc cref="DecodeLayer565(ReadOnlySpan{byte}, int, int, Span{byte})"/>
    /// <remarks><paramref name="originX"/>/<paramref name="originY"/> place the layer within the image:
    /// a layer carries its own rect, which is frequently inset from the frame's.</remarks>
    public static unsafe void DecodeLayer565(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        int originX,
        int originY,
        Span<byte> destination
    )
    {
        WalkStream(stream, dstWidth, dstHeight, originX, originY, bits: 2, &Write565Pixel, destination);
    }

    /// <summary>
    /// Decode a bits=1 alpha/shadow layer at the layer's own origin. Runs LAST for GIType 2 — it both
    /// sets the alpha and un-premultiplies the color the earlier layers laid down.
    /// </summary>
    public static unsafe void DecodeAlphaLayer(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        int originX,
        int originY,
        Span<byte> destination
    )
    {
        WalkStream(stream, dstWidth, dstHeight, originX, originY, bits: 1, &WriteAlphaPixel, destination);
    }

    /// <summary>
    /// Walks one encoded layer payload, writing pixels through <paramref name="writePixel"/>.
    /// <para>
    /// The cursor is a per-row (x, y) pair, NOT a linear pixel counter: opcode 0x00/0x80 means "start
    /// the next scanline", which resets x to 0 wherever the row happened to stop, and a short opcode
    /// skips forward WITHIN the current row. A linear counter gets those two cases wrong the moment a
    /// row does not encode exactly its full width, sliding the rest of the layer diagonally.
    /// </para>
    /// <para>
    /// <paramref name="originX"/>/<paramref name="originY"/> offset the layer inside the image. GI
    /// layers carry their own rect and are routinely inset from the frame's, so ignoring it draws the
    /// layer in the wrong place.
    /// </para>
    /// </summary>
    private static unsafe void WalkStream(
        ReadOnlySpan<byte> stream,
        int dstWidth,
        int dstHeight,
        int originX,
        int originY,
        int bits,
        delegate* <ReadOnlySpan<byte>, Span<byte>, void> writePixel,
        Span<byte> destination
    )
    {
        if (stream.Length < LayerHeaderSize)
        {
            return;
        }

        int layerWidth = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(4, 4));
        int layerHeight = (int)BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(8, 4));

        if (layerWidth <= 0 || layerHeight <= 0)
        {
            return;
        }

        ReadOnlySpan<byte> payload = stream[LayerHeaderSize..];
        int dat = 0;
        int x = 0,
            y = 0;

        while (dat < payload.Length && y < layerHeight)
        {
            byte c = payload[dat];
            dat++;

            if (c == 0 || c == 0x80)
            {
                x = 0;
                y++;
                continue;
            }

            if ((c & 0x80) != 0)
            {
                int count = c & 0x7F;
                for (int n = 0; n < count; n++)
                {
                    if (dat + bits > payload.Length)
                    {
                        return;
                    }

                    int destX = originX + x;
                    int destY = originY + y;
                    if (destX >= 0 && destY >= 0 && destX < dstWidth && destY < dstHeight)
                    {
                        int dstOffset = (destY * dstWidth + destX) * 4;
                        writePixel(payload.Slice(dat, bits), destination.Slice(dstOffset, 4));
                    }

                    x++;
                    dat += bits;
                }
            }
            else
            {
                x += c;
            }
        }
    }

    /// <summary>
    /// Each opaque byte is an alpha index in 0..63, so the pixel's alpha becomes (63 - input) * 4.
    /// The color layers that ran before this one stored their pixels ALREADY MULTIPLIED by that alpha,
    /// so a partially transparent pixel also has its BGR divided back out here — which is why the
    /// alpha layer must be decoded last, with the color already in place.
    /// </summary>
    private static void WriteAlphaPixel(ReadOnlySpan<byte> input, Span<byte> destination) =>
        ApplyAlphaSample(input[0], destination);

    /// <summary>Applies one 6-bit alpha sample to a pixel whose color is already in place, undoing that
    /// color's premultiplication. Shared by the standalone shadow layer (GIType 2) and the alpha carried
    /// inside an indexed palette entry (GIType 3).</summary>
    private static void ApplyAlphaSample(byte sample, Span<byte> destination)
    {
        int alpha = (63 - sample) << 2;
        if (alpha < 0)
        {
            alpha = 0;
        }
        if (alpha > 255)
        {
            alpha = 255;
        }

        // Fully clear and fully opaque pixels carry no premultiplication to undo: at 255 the stored
        // color IS the color, and at 0 nothing is visible either way.
        if (alpha != 0 && alpha != 255)
        {
            destination[0] = UnPremultiplyChannel(destination[0], alpha);
            destination[1] = UnPremultiplyChannel(destination[1], alpha);
            destination[2] = UnPremultiplyChannel(destination[2], alpha);
        }
        destination[3] = (byte)alpha;
    }

    /// <summary>
    /// Divides a premultiplied channel back out, in the source's own 6-bit alpha space:
    /// <c>round(source * 63 / alpha) &lt;&lt; 2</c>. Half-to-even matches the rounding the
    /// ranger-tools reference decoder uses, so output stays comparable against it byte for byte.
    /// </summary>
    internal static byte UnPremultiplyChannel(byte source, int alpha)
    {
        int scaled = (int)System.Math.Round(source * 63.0 / alpha, System.MidpointRounding.ToEven) << 2;
        if (scaled > 255)
        {
            scaled = 255;
        }
        if (scaled < 0)
        {
            scaled = 0;
        }
        return (byte)scaled;
    }

    private static void Write565Pixel(ReadOnlySpan<byte> input, Span<byte> destination)
    {
        ushort packed = (ushort)(input[0] | (input[1] << 8));
        int r5 = (packed >> 11) & 0x1F;
        int g6 = (packed >> 5) & 0x3F;
        int b5 = packed & 0x1F;
        destination[0] = Expand(b5, 31);
        destination[1] = Expand(g6, 63);
        destination[2] = Expand(r5, 31);
        destination[3] = 0xFF;
    }

    /// <summary>A 5- or 6-bit channel widened to 8 bits; <paramref name="max"/> is 31 or 63.</summary>
    internal static byte Expand(int value, int max) => (byte)((value * 255 + 1) / max);
}

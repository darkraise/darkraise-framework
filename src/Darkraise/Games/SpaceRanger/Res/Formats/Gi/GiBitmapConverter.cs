using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

public static class GiBitmapConverter
{
    public static bool CanConvert(GiImage image)
    {
        if (image.Layers.Count == 0)
        {
            return false;
        }
        PixelFormat format = image.Masks.ToPixelFormat();
        return image.Type switch
        {
            GiType.Uncompressed => format is PixelFormat.Bgra32 or PixelFormat.Rgb565,
            GiType.Encoded565 => format == PixelFormat.Rgb565,
            GiType.Encoded565WithShadow => format == PixelFormat.Rgb565 && image.Layers.Count >= 3,
            GiType.IndexedEncoded => format == PixelFormat.Rgb565 && image.Layers.Count >= 2,
            // Palette entries are literal BGRA, so this one does not depend on the header's bit masks.
            GiType.Indexed8 => image.Layers.Count >= 2 && image.Layers[1].Data.Length >= 4,
            _ => false,
        };
    }

    public static RawBitmap ToRawBitmap(GiImage image)
    {
        if (!CanConvert(image))
        {
            throw new NotSupportedException(
                $"GiBitmapConverter does not yet support GiType={image.Type} with masks {image.Masks}."
            );
        }

        return image.Type switch
        {
            GiType.Uncompressed when image.Masks.ToPixelFormat() == PixelFormat.Bgra32 => ConvertBgra32(image),
            GiType.Uncompressed => ConvertRgb565(image),
            GiType.Encoded565 => ConvertEncoded565(image),
            GiType.Encoded565WithShadow => ConvertEncoded565WithShadow(image),
            GiType.IndexedEncoded => ConvertIndexedEncoded(image),
            GiType.Indexed8 => ConvertIndexed8(image),
            _ => throw new NotSupportedException($"GIType {image.Type} not implemented."),
        };
    }

    private static RawBitmap ConvertBgra32(GiImage image)
    {
        GiLayer layer = image.Layers[0];
        int width = image.Width;
        int height = image.Height;
        int strideBytes = width * 4;
        byte[] pixels = new byte[strideBytes * height];

        // Source is bottom-up: row 0 in file is the bottom row on screen. Flip on copy.
        for (int y = 0; y < height; y++)
        {
            int srcRow = (height - 1 - y) * strideBytes;
            int dstRow = y * strideBytes;
            Buffer.BlockCopy(layer.Data, srcRow, pixels, dstRow, strideBytes);
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static RawBitmap ConvertRgb565(GiImage image)
    {
        GiLayer layer = image.Layers[0];
        int width = image.Width;
        int height = image.Height;
        int srcStride = width * 2;
        int dstStride = width * 4;
        byte[] pixels = new byte[dstStride * height];

        for (int y = 0; y < height; y++)
        {
            int srcRow = y * srcStride;
            int dstRow = y * dstStride;
            for (int x = 0; x < width; x++)
            {
                int srcOffset = srcRow + x * 2;
                int dstOffset = dstRow + x * 4;
                ushort packed = (ushort)(layer.Data[srcOffset] | (layer.Data[srcOffset + 1] << 8));

                int r5 = (packed >> 11) & 0x1F;
                int g6 = (packed >> 5) & 0x3F;
                int b5 = packed & 0x1F;

                pixels[dstOffset + 0] = (byte)((b5 * 255 + 1) / 31); // B
                pixels[dstOffset + 1] = (byte)((g6 * 255 + 1) / 63); // G
                pixels[dstOffset + 2] = (byte)((r5 * 255 + 1) / 31); // R
                pixels[dstOffset + 3] = 0xFF; // A
            }
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static RawBitmap ConvertEncoded565(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        GiLayer layer = image.Layers[0];
        if (layer.Data.Length > 0)
        {
            GiEncodedStreamDecoder.DecodeLayer565(
                layer.Data,
                width,
                height,
                layer.StartX - image.StartX,
                layer.StartY - image.StartY,
                pixels
            );
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    /// <summary>
    /// Three layers, painted in file order: 0 = body color, 1 = outline color, 2 = 6-bit alpha.
    /// <para>
    /// The alpha layer MUST come last. Both color layers store premultiplied 565 values, and the alpha
    /// pass is what divides that multiplication back out — running it first (as this did) left the color
    /// premultiplied and let the color layers' own <c>A = 255</c> overwrite the alpha, so a frame whose
    /// color layers covered the whole image came out opaque with a black surround.
    /// </para>
    /// </summary>
    private static RawBitmap ConvertEncoded565WithShadow(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        DecodeColorLayer(image, image.Layers[0], width, height, pixels);
        DecodeColorLayer(image, image.Layers[1], width, height, pixels);

        GiLayer alpha = image.Layers[2];
        if (alpha.Data.Length > 0)
        {
            GiEncodedStreamDecoder.DecodeAlphaLayer(
                alpha.Data,
                width,
                height,
                alpha.StartX - image.StartX,
                alpha.StartY - image.StartY,
                pixels
            );
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    /// <summary>
    /// Two indexed layers (ResEditor's GIType 3): layer 0 is the body, its palette entries plain RGB565;
    /// layer 1 is the outline, its 4-byte palette entries carrying a 6-bit alpha alongside the color.
    /// Same body-then-outline order as <see cref="ConvertEncoded565WithShadow"/>, except the alpha rides
    /// in the second layer's palette rather than arriving as a third layer.
    /// </summary>
    private static RawBitmap ConvertIndexedEncoded(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        DecodeIndexedLayer(image, image.Layers[0], paletteEntryBytes: 2, width, height, pixels);
        DecodeIndexedLayer(image, image.Layers[1], paletteEntryBytes: 4, width, height, pixels);

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    /// <summary>
    /// ResEditor's GIType 4: layer 0 is one plain 8-bit index per pixel (no run-length opcodes — the
    /// original hands it to <c>OKGF_AlphaSimpleBufPalAlpha_Copy_32</c>, a straight indexed copy), layer 1
    /// is a 32-bit BGRA palette. The image is sized from LAYER 0's rect, not the frame's, matching
    /// ConvertGIFour; and unlike every other encoded type this one is not vertically flipped.
    /// </summary>
    private static RawBitmap ConvertIndexed8(GiImage image)
    {
        GiLayer indices = image.Layers[0];
        GiLayer palette = image.Layers[1];

        int width = indices.FinishX - indices.StartX;
        int height = indices.FinishY - indices.StartY;
        if (width <= 0 || height <= 0)
        {
            width = image.Width;
            height = image.Height;
        }

        byte[] pixels = new byte[width * height * 4];
        int entries = palette.Data.Length / 4;

        for (int i = 0; i < width * height; i++)
        {
            if (i >= indices.Data.Length)
            {
                break;
            }
            int entry = indices.Data[i];
            if (entry >= entries)
            {
                continue; // out-of-range index: leave the pixel transparent rather than reading past the palette
            }
            int src = entry * 4;
            int dst = i * 4;
            pixels[dst] = palette.Data[src];
            pixels[dst + 1] = palette.Data[src + 1];
            pixels[dst + 2] = palette.Data[src + 2];
            pixels[dst + 3] = palette.Data[src + 3];
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static void DecodeIndexedLayer(
        GiImage image,
        GiLayer layer,
        int paletteEntryBytes,
        int width,
        int height,
        byte[] pixels
    )
    {
        if (layer.Data.Length == 0)
        {
            return;
        }
        GiEncodedStreamDecoder.DecodeIndexedLayer(
            layer.Data,
            width,
            height,
            layer.StartX - image.StartX,
            layer.StartY - image.StartY,
            paletteEntryBytes,
            pixels
        );
    }

    private static void DecodeColorLayer(GiImage image, GiLayer layer, int width, int height, byte[] pixels)
    {
        if (layer.Data.Length == 0)
        {
            return;
        }
        GiEncodedStreamDecoder.DecodeLayer565(
            layer.Data,
            width,
            height,
            layer.StartX - image.StartX,
            layer.StartY - image.StartY,
            pixels
        );
    }
}
